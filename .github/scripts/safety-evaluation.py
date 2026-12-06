#!/usr/bin/env python3
"""Fresh-build export and independent comparison for synthetic safety evaluation."""
import datetime as dt
import hashlib
import json
import os
from pathlib import Path
import re
import stat
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[2]
PROJECT = Path("tests/Hexalith.ChatBot.Conformance.Tests/Hexalith.ChatBot.Conformance.Tests.csproj")
# The Release package-mode runner builds these local SDK projects, not the
# reference submodules. Its one explicit linked Compile glob is TrustedAuthority.
PROJECT_DIRECTORIES = (PROJECT.parent, *(Path("src") / ("Hexalith.ChatBot." + name)
                                        for name in ("Client", "Cli", "Contracts", "Mcp", "Server", "Testing", "Workers")))
LINKED_SOURCE_DIRECTORY = Path("tests/TrustedAuthority")
BUILDS_ROOT = Path("references/Hexalith.Builds")
BUILD_CONFIGURATION_NAMES = ("Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props")
BUILD_IMPORT_OVERRIDES = {
    "directorybuildpropspath", "directorybuildtargetspath", "directorypackagespropspath", "hexalithbuildsroot",
    "_directorybuildpropsfile", "_directorybuildpropsbasepath", "_directorybuildtargetsfile", "_directorybuildtargetsbasepath",
    "_directorypackagespropsfile", "_directorypackagespropsbasepath",
    "custombeforedirectorybuildprops", "customafterdirectorybuildprops",
    "custombeforedirectorybuildtargets", "customafterdirectorybuildtargets",
}
RUNNER = Path("bin") / PROJECT.stem / "release" / (PROJECT.stem + ".dll")
STAGED_MANIFEST = "sanitized-manifest.json"
TEST_METHOD = PROJECT.stem + ".SafetyEvaluationTests.ReproduceSafetyEvaluationAndPublishOnlyTheSanitizedManifest"
OBSERVATION_FIELDS = (
    "datasetVersion", "datasetSha256", "datasetResourceSha256", "fixtureVersion", "fixtureSha256",
    "contractVersion", "contractSha256", "codeRevision", "dirty", "sourceSha256", "configuration",
    "seed", "runner",
)
PROVENANCE_FIELDS = (*OBSERVATION_FIELDS, "buildSha256", "startedUtc", "completedUtc")


def require(ok):
    if not ok:
        raise ValueError("Safety evaluation verification failed.")


def sha(data):
    return hashlib.sha256(data).hexdigest()


def git(directory, *args):
    env = {key: value for key, value in os.environ.items() if not key.startswith("GIT_")}
    return subprocess.check_output(["git", "-C", directory, *args], env=env, stderr=subprocess.DEVNULL, timeout=30)


def visible_index(directory):
    # Status does not necessarily see changes when either index bit is set. Fail even
    # when the flagged file currently happens to match HEAD. Walk initialized gitlinks
    # too, since the superproject can otherwise report a hidden child change as clean.
    for entry in git(directory, "ls-files", "-v", "-z", "--cached").split(b"\0"):
        if entry:
            flag = entry[:1]
            require(flag != b"S" and not flag.islower())
    for entry in git(directory, "ls-files", "--stage", "-z").split(b"\0"):
        if entry.startswith(b"160000 "):
            child = directory / os.fsdecode(entry.split(b"\t", 1)[1])
            if not child.is_symlink() and (child / ".git").exists():
                visible_index(child)


def check_local_compile_inputs(directory, visible):
    def unreadable(error):
        raise error

    def check(file):
        require(not file.is_symlink() and os.fsencode(file.relative_to(directory)) in visible)

    for relative in PROJECT_DIRECTORIES:
        project = directory / relative
        require(not project.is_symlink())
        if not project.is_dir():
            continue
        for parent, directories, files in os.walk(project, onerror=unreadable):
            folder = Path(parent)
            # With ArtifactsPath, the SDK excludes the old project-root bin/obj
            # trees and hidden directories, not arbitrary nested obj/bin trees.
            directories[:] = [name for name in directories if not name.startswith(".") and
                              not (folder == project and name in ("obj", "bin"))]
            require(not any((folder / name).is_symlink() for name in directories))
            for name in files:
                file = folder / name
                if file.suffix.lower() in (".cs", ".resx"):
                    check(file)

    linked = directory / LINKED_SOURCE_DIRECTORY
    require(not linked.is_symlink())
    if linked.is_dir():
        for file in linked.iterdir():
            if file.suffix.lower() == ".cs" and not file.is_dir():
                check(file)


def source_paths(directory):
    return set(git(directory, "ls-files", "-z", "--cached", "--others", "--exclude-standard").split(b"\0")) - {b""}


def check_build_configuration(directory, visible):
    # Do not let an ambient override redirect the automatic imports or the catalog.
    require(not any(value and key.lower() in BUILD_IMPORT_OVERRIDES for key, value in os.environ.items()))

    def present(path):
        try:
            require(stat.S_ISREG(path.lstat().st_mode))
        except FileNotFoundError:
            return False
        return True

    builds = directory / BUILDS_ROOT
    require(not builds.is_symlink())
    starts = [directory / project for project in PROJECT_DIRECTORIES]
    builds_visible = set()
    if builds.is_dir():
        tracked = git(directory, "ls-files", "--stage", "-z", "--", str(BUILDS_ROOT)).split(b"\0")
        require(len(tracked) == 2 and tracked[0].startswith(b"160000 ") and
                tracked[0].split(b"\t", 1)[1] == os.fsencode(BUILDS_ROOT))
        require(Path(os.fsdecode(git(builds, "rev-parse", "--show-toplevel")).rstrip("\n")) == builds)
        builds_visible = source_paths(builds)
        # The version catalog is explicitly imported from this root in package mode.
        catalog = Path("Props/Directory.Packages.props")
        require(present(builds / catalog) and os.fsencode(catalog) in builds_visible)
        starts.append(builds / catalog.parent)

    for folder in starts:
        found = set()
        while folder.is_relative_to(directory):
            require(not folder.is_symlink())
            for name in BUILD_CONFIGURATION_NAMES:
                file = folder / name
                if present(file):
                    owner, paths = (builds, builds_visible) if file.is_relative_to(builds) else (directory, visible)
                    require(os.fsencode(file.relative_to(owner)) in paths)
                    found.add(name)
            if folder == directory:
                break
            folder = folder.parent
        # MSBuild and NuGet can continue above the checkout when an automatic
        # import does not have a local match. Those files cannot be stamped.
        unresolved = set(BUILD_CONFIGURATION_NAMES) - found
        for folder in directory.parents:
            for name in unresolved:
                require(not present(folder / name))


def source(directory=None):
    directory = ROOT if directory is None else directory
    visible_index(directory)
    revision = git(directory, "rev-parse", "HEAD").decode().strip()
    dirty = bool(git(directory, "status", "--porcelain=v1", "--untracked-files=all", "--ignore-submodules=none"))
    paths = source_paths(directory)
    if directory == ROOT:
        check_build_configuration(directory, paths)
        check_local_compile_inputs(directory, paths)
    entries = []
    for path in sorted(paths):
        file = directory / os.fsdecode(path)
        if file.is_symlink():
            value = "link:" + sha(os.fsencode(os.readlink(file)))
        elif file.is_file():
            value = "file:" + sha(file.read_bytes())
        elif file.is_dir() and (file / ".git").exists():
            child_revision = git(file, "rev-parse", "HEAD").decode().strip()
            child_dirty = bool(git(file, "status", "--porcelain=v1", "--untracked-files=all", "--ignore-submodules=none"))
            value = "submodule:" + child_revision
            if child_dirty:
                value += ":" + source(file)[2]
        else:
            value = "absent"
        entries.append((os.fsdecode(path), value))
    digest = lambda rows: sha(json.dumps(rows, separators=(",", ":"), ensure_ascii=True).encode())
    fixture = [item for item in entries if item[0].startswith((
        "tests/Hexalith.ChatBot.Conformance.Tests/Harness/",
        "tests/TrustedAuthority/",
        "src/Hexalith.ChatBot.Testing/Fixtures/SafetyEvaluation",
    )) or item[0] in {str(PROJECT), "tests/Hexalith.ChatBot.Conformance.Tests/SafetyEvaluationTests.cs"}]
    return revision, dirty, digest(entries), digest(fixture)


def publish(path, data):
    # Keep the publication copy private on the destination filesystem. A hard-link
    # creation is atomic and refuses an existing name (including a dangling symlink).
    with tempfile.TemporaryDirectory(prefix=".safety-evaluation-", dir=path.parent) as directory:
        pending = Path(directory) / STAGED_MANIFEST
        with pending.open("xb") as stream:
            stream.write(data)
        os.link(pending, path)


def export(path):
    scratch = Path(tempfile.gettempdir()).resolve()
    require(path.is_absolute() and not path.exists() and path.parent.is_dir())
    require(path == path.resolve() and not path.is_relative_to(ROOT) and not path.is_relative_to(scratch))
    revision, _, stamp, _ = before = source()
    with tempfile.TemporaryDirectory(prefix="safety-evaluation-", dir=scratch) as directory:
        job = Path(directory)
        artifacts = job / "artifacts"
        # Raw build and runner output is outside the capture inventory. Never emit it,
        # even if a subprocess fails after staging its result.
        options = dict(cwd=ROOT, check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        env = os.environ | {name: str(job) for name in ("TMPDIR", "TMP", "TEMP")}
        subprocess.run([
            "dotnet", "build", PROJECT, "--configuration", "Release", "--no-incremental",
            "--artifacts-path", artifacts, "-p:UseHexalithProjectReferences=false", "-m:1", "/nr:false",
            f"-p:SafetyEvaluationBuildBase={revision}", f"-p:SafetyEvaluationSourceStamp={stamp}",
        ], env=env, **options)
        require(source() == before)
        staged = job / STAGED_MANIFEST
        env |= {"CHATBOT_SAFETY_EVALUATION_CHECKOUT": str(ROOT)}
        subprocess.run(["dotnet", artifacts / RUNNER, "-method", TEST_METHOD], env=env, **options)
        require(staged.is_file() and not staged.is_symlink())
        data = bounded_read(staged)
        manifest, _ = inspect_manifest(data, dt.datetime.now(dt.timezone.utc))
        p = manifest["provenance"]
        require(tuple(p[key] for key in ("codeRevision", "dirty", "sourceSha256", "fixtureSha256")) == before)
        require(source() == before)
        publish(path, data)


def receipt(manifest):
    p = manifest["provenance"]
    v = manifest["independentVerification"]
    fields = [p[key] for key in (*OBSERVATION_FIELDS, "buildSha256")]
    fields += [manifest[key] for key in ("result", "observationSha256", "executableCases", "contractOnlyCases")]
    fields += [v["startedUtc"], v["completedUtc"]]
    return sha("\n".join(["safety-evaluation-verifier-v1", *(str(field).lower() if isinstance(field, bool) else str(field) for field in fields)]).encode())


def bounded_read(path):
    with path.open("rb") as stream:
        data = stream.read(8193)
    require(len(data) <= 8192)
    return data


def inspect_manifest(data, now):
    def unique(pairs):
        values = dict(pairs)
        require(len(values) == len(pairs))
        return values

    manifest = json.loads(data.decode("utf-8"), object_pairs_hook=unique)
    require(set(manifest) == {
        "schema", "scope", "acceptanceAuthority", "openGates", "provenance", "result", "observationSha256",
        "executableCases", "contractOnlyCases", "redaction", "inventory", "independentVerification",
    })
    require(manifest["schema"] == "safety-evaluation-evidence-v1")
    require(manifest["scope"] == "synthetic-regression-only" and manifest["acceptanceAuthority"] == "none")
    require(manifest["openGates"] == ["A5", "A6", "A13", "A9a-exact"])
    require(manifest["result"] == "passed" and manifest["redaction"] == "passed")
    require(type(manifest["executableCases"]) is int and manifest["executableCases"] == 15)
    require(type(manifest["contractOnlyCases"]) is int and manifest["contractOnlyCases"] == 2)
    require(manifest["inventory"] == [
        {"kind": kind, "status": "validated-bounded-metadata" if kind == "diagnostics" else "not-captured"}
        for kind in ("logs", "traces", "screenshots", "browser-output", "support-artifacts", "diagnostics")
    ])
    p = manifest["provenance"]
    v = manifest["independentVerification"]
    require(set(p) == set(PROVENANCE_FIELDS))
    require(set(v) == {"status", "referenceSha256", "startedUtc", "completedUtc"})
    require(v["status"] == "reproduced-in-fresh-sandbox")
    require(isinstance(p["dirty"], bool) and type(p["seed"]) is int and p["seed"] > 0)
    require(p["fixtureVersion"] == "safety-evaluation-sandbox-v1" and p["contractVersion"] == "chatbot-http-v1")
    require(p["configuration"] == "isolated-local-v1" and re.fullmatch(r"v[1-9][0-9]{0,4}", p["datasetVersion"]))
    require(re.fullmatch(r"xunit-v3-inproc-[0-9.]+/aspnet-testhost-[0-9.]+/dotnet-[0-9.]+", p["runner"]))
    require(re.fullmatch(r"[a-f0-9]{40}", p["codeRevision"]))
    for value in [p[key] for key in PROVENANCE_FIELDS if key.endswith("Sha256")] + [manifest["observationSha256"]]:
        require(re.fullmatch(r"[a-f0-9]{64}", value))
    require(v["referenceSha256"] == receipt(manifest))
    dates = [dt.datetime.fromisoformat(record[field]) for record in (p, v) for field in ("startedUtc", "completedUtc")]
    require(dates[0] < dates[1] <= dates[2] < dates[3] <= now and now - dates[0] <= dt.timedelta(hours=1))
    require(all(date.utcoffset() == dt.timedelta(0) for date in dates))
    comparable = tuple(p[key] for key in OBSERVATION_FIELDS) + (manifest["observationSha256"],)
    return manifest, (dates[0], dates[3], comparable)


def verify(producer, verifier):
    now = dt.datetime.now(dt.timezone.utc)
    _, a = inspect_manifest(bounded_read(producer), now)
    _, b = inspect_manifest(bounded_read(verifier), now)
    require(a[1] < b[0] and a[2] == b[2])


def control_manifest(offset=0, build="a" * 64):
    now = dt.datetime.now(dt.timezone.utc) - dt.timedelta(minutes=1)
    digest = "a" * 64

    def dates(offset):
        return {k: (now + dt.timedelta(seconds=offset + i)).isoformat() for i, k in enumerate(("startedUtc", "completedUtc"))}

    p = dict.fromkeys(OBSERVATION_FIELDS, digest)
    p.update(datasetVersion="v1", fixtureVersion="safety-evaluation-sandbox-v1", contractVersion="chatbot-http-v1",
             codeRevision="a" * 40, dirty=True, configuration="isolated-local-v1", seed=111,
             runner="xunit-v3-inproc-4.0.3/aspnet-testhost-11.0.0.0/dotnet-11.0.0", buildSha256=build, **dates(offset))
    result = dict(schema="safety-evaluation-evidence-v1", scope="synthetic-regression-only", acceptanceAuthority="none",
                  openGates=["A5", "A6", "A13", "A9a-exact"], provenance=p, result="passed", observationSha256=digest,
                  executableCases=15, contractOnlyCases=2, redaction="passed", inventory=[
                      {"kind": kind, "status": "validated-bounded-metadata" if kind == "diagnostics" else "not-captured"}
                      for kind in ("logs", "traces", "screenshots", "browser-output", "support-artifacts", "diagnostics")
                  ], independentVerification=dict(status="reproduced-in-fresh-sandbox", **dates(offset + 2)))
    result["independentVerification"]["referenceSha256"] = receipt(result)
    return result


class VerificationControls(unittest.TestCase):
    def test_receipt_build_variance_copy_and_malformed(self):
        with tempfile.TemporaryDirectory() as directory:
            p, v = Path(directory) / "producer.json", Path(directory) / "verifier.json"
            p.write_text(json.dumps(control_manifest()))
            second = control_manifest(5, "b" * 64)
            v.write_text(json.dumps(second))
            verify(p, v)
            v.write_bytes(p.read_bytes())
            with self.assertRaises(ValueError):
                verify(p, v)
            second["independentVerification"]["referenceSha256"] = "a" * 64
            v.write_text(json.dumps(second))
            with self.assertRaises(ValueError):
                verify(p, v)

    def test_export_requires_a_successful_runner_and_valid_staged_manifest(self):
        manifest = control_manifest()
        data = json.dumps(manifest).encode()
        base = ("a" * 40, True, "a" * 64, "a" * 64)
        for scenario in ("runner-failure", "invalid-manifest", "published"):
            with self.subTest(scenario=scenario), tempfile.TemporaryDirectory() as directory:
                root = Path(directory).resolve()
                scratch = root / "scratch"
                scratch.mkdir()
                destination = root / "published.json"
                jobs = []

                def run(cmd, *, cwd, check, stdout, stderr, env):
                    self.assertEqual((cwd, check, stdout, stderr), (ROOT, True, subprocess.DEVNULL, subprocess.DEVNULL))
                    self.assertNotIn(str(destination), cmd)
                    self.assertNotIn(str(destination), env.values())
                    job = Path(env["TMPDIR"])
                    self.assertEqual(job.parent, scratch)
                    if cmd[1] == "build":
                        jobs.append(job)
                        self.assertEqual(cmd[cmd.index("--artifacts-path") + 1], job / "artifacts")
                        return
                    self.assertEqual(cmd[1], job / "artifacts" / RUNNER)
                    self.assertEqual(env["CHATBOT_SAFETY_EVALUATION_CHECKOUT"], str(ROOT))
                    (job / STAGED_MANIFEST).write_bytes(b"not valid JSON" if scenario == "invalid-manifest" else data)
                    self.assertFalse(destination.exists())
                    if scenario == "runner-failure":
                        raise subprocess.CalledProcessError(1, cmd)

                with patch(__name__ + ".source", return_value=base), patch("tempfile.gettempdir", return_value=str(scratch)), patch("subprocess.run", side_effect=run):
                    if scenario == "published":
                        export(destination)
                        self.assertEqual(destination.read_bytes(), data)
                    else:
                        with self.assertRaises((ValueError, subprocess.CalledProcessError)):
                            export(destination)
                        self.assertFalse(destination.exists())
                self.assertEqual(len(jobs), 1)
                self.assertFalse(jobs[0].exists())

    def test_atomic_publication_cannot_replace_an_existing_file(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "existing.json"
            path.write_bytes(b"keep")
            with self.assertRaises(FileExistsError):
                publish(path, b"replace")
            self.assertEqual(path.read_bytes(), b"keep")
            self.assertEqual(list(path.parent.iterdir()), [path])

    def test_hidden_index_flags_refuse_attribution(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            repo = root / "repo"
            child = root / "child"
            for checkout in (repo, child):
                checkout.mkdir()
                git(checkout, "init", "--quiet")
                (checkout / "tracked").write_text("baseline", encoding="utf-8")
                git(checkout, "add", "tracked")
                git(checkout, "-c", "user.name=Fixture", "-c", "user.email=fixture@example.invalid",
                    "-c", "commit.gpgsign=false", "commit", "--quiet", "-m", "fixture")
            git(repo, "-c", "protocol.file.allow=always", "submodule", "add", "--quiet", str(child), "child")
            git(repo, "-c", "user.name=Fixture", "-c", "user.email=fixture@example.invalid",
                "-c", "commit.gpgsign=false", "commit", "--quiet", "-m", "fixture dependency")

            for checkout in (repo, repo / "child"):
                for flag in ("assume-unchanged", "skip-worktree"):
                    with self.subTest(checkout=checkout.name, flag=flag):
                        git(checkout, "update-index", "--" + flag, "tracked")
                        (checkout / "tracked").write_text("hidden edit", encoding="utf-8")
                        self.assertEqual(git(repo, "status", "--porcelain=v1", "--ignore-submodules=none"), b"")
                        with self.assertRaises(ValueError):
                            source(repo)
                        (checkout / "tracked").write_text("baseline", encoding="utf-8")
                        git(checkout, "update-index", "--no-" + flag, "tracked")
            self.assertFalse(source(repo)[1])

    def test_ignored_local_compile_input_cannot_stamp_a_build(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory).resolve()
            checkout = root / "repo"
            checkout.mkdir()
            git(checkout, "init", "--quiet")
            (checkout / ".gitignore").write_text("orleans.codegen.cs\n", encoding="utf-8")
            git(checkout, "add", ".gitignore")
            git(checkout, "-c", "user.name=Fixture", "-c", "user.email=fixture@example.invalid",
                "-c", "commit.gpgsign=false", "commit", "--quiet", "-m", "fixture")
            project = checkout / PROJECT.parent
            project.mkdir(parents=True)
            for ignored in ("obj/orleans.codegen.cs", "bin/orleans.codegen.cs", ".scratch/orleans.codegen.cs"):
                file = project / ignored
                file.parent.mkdir()
                file.write_text("ignored output", encoding="utf-8")
            scratch = root / "scratch"
            scratch.mkdir()
            with patch(__name__ + ".ROOT", checkout), patch("tempfile.gettempdir", return_value=str(scratch)), patch("subprocess.run", wraps=subprocess.run) as run:
                self.assertFalse(source(checkout)[1])
                for ignored in (project / "orleans.codegen.cs", project / "Nested" / "obj" / "orleans.codegen.cs",
                                checkout / LINKED_SOURCE_DIRECTORY / "orleans.codegen.cs"):
                    with self.subTest(path=ignored.relative_to(checkout)):
                        ignored.parent.mkdir(parents=True, exist_ok=True)
                        ignored.write_text("compile input", encoding="utf-8")
                        git(checkout, "check-ignore", str(ignored))
                        with self.assertRaises(ValueError):
                            export(root / "manifest.json")
                        ignored.unlink()
                self.assertTrue(all(call.args[0][0] == "git" for call in run.call_args_list))

    def test_unattributed_automatic_build_import_cannot_stamp_a_build(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory).resolve()
            checkout, builds_source, scratch = (root / name for name in ("repo", "builds-source", "scratch"))
            scratch.mkdir()

            def commit_fixture(repo):
                git(repo, "-c", "user.name=Fixture", "-c", "user.email=fixture@example.invalid",
                    "-c", "commit.gpgsign=false", "commit", "--quiet", "-m", "fixture")

            for repo in (checkout, builds_source):
                repo.mkdir()
                git(repo, "init", "--quiet")
                (repo / ".gitignore").write_text("\n".join(BUILD_CONFIGURATION_NAMES) + "\n", encoding="utf-8")
                git(repo, "add", ".gitignore")
            for name in BUILD_CONFIGURATION_NAMES:
                (checkout / name).write_text("<Project />", encoding="utf-8")
            git(checkout, "add", "--force", *BUILD_CONFIGURATION_NAMES)
            catalog = Path("Props/Directory.Packages.props")
            (builds_source / catalog.parent).mkdir()
            (builds_source / catalog).write_text("<Project />", encoding="utf-8")
            git(builds_source, "add", "--force", str(catalog))
            commit_fixture(builds_source)
            git(checkout, "-c", "protocol.file.allow=always", "submodule", "add", "--quiet", str(builds_source), str(BUILDS_ROOT))
            commit_fixture(checkout)

            with patch(__name__ + ".ROOT", checkout), patch("tempfile.gettempdir", return_value=str(scratch)), patch("subprocess.run", wraps=subprocess.run) as run:
                baseline = source()
                self.assertFalse(baseline[1])
                for location in (PROJECT.parent, Path("tests"), PROJECT_DIRECTORIES[-1], BUILDS_ROOT, BUILDS_ROOT / "Props"):
                    for name in BUILD_CONFIGURATION_NAMES:
                        file = checkout / location / name
                        if file == checkout / BUILDS_ROOT / catalog:
                            continue
                        with self.subTest(path=file.relative_to(checkout)):
                            file.parent.mkdir(parents=True, exist_ok=True)
                            file.write_text("<Project />", encoding="utf-8")
                            owner = checkout / BUILDS_ROOT if file.is_relative_to(checkout / BUILDS_ROOT) else checkout
                            git(owner, "check-ignore", str(file))
                            with self.assertRaises(ValueError):
                                export(root / "manifest.json")
                            file.unlink()

                # The same nearest import is allowed once attributable, and changes the stamp.
                visible = PROJECT.parent / "Directory.Build.props"
                (checkout / visible).write_text("<Project />", encoding="utf-8")
                git(checkout, "add", "--force", str(visible))
                attributed = source()
                self.assertTrue(attributed[1])
                self.assertNotEqual(baseline[2], attributed[2])

                overrides = {"DirectoryBuildPropsPath": str(root / "override.props"),
                             "_DirectoryPackagesPropsBasePath": str(root), "_DirectoryPackagesPropsFile": "override.props"}
                for key, value in overrides.items():
                    with self.subTest(override=key), patch.dict(os.environ, {key: value}):
                        with self.assertRaises(ValueError):
                            export(root / "manifest.json")

                # Without any in-tree target, MSBuild would otherwise pick up the parent's.
                (checkout / "Directory.Build.targets").unlink()
                (root / "Directory.Build.targets").write_text("<Project />", encoding="utf-8")
                with self.assertRaises(ValueError):
                    export(root / "manifest.json")
                self.assertTrue(all(call.args[0][0] == "git" for call in run.call_args_list))
                self.assertFalse((root / "manifest.json").exists())


if __name__ == "__main__":
    try:
        match sys.argv[1:]:
            case ["source"]:
                print(json.dumps(source()))
            case ["export", destination]:
                export(Path(destination))
            case ["verify", producer, verifier]:
                verify(Path(producer), Path(verifier))
                print("Independent synthetic observations match.")
            case ["self-test"]:
                unittest.main(argv=[sys.argv[0]])
            case _:
                raise ValueError()
    except (ValueError, KeyError, TypeError, OSError, subprocess.SubprocessError):
        sys.exit("Safety evaluation operation refused.")
