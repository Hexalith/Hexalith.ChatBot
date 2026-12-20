"""Exercise recovery hook cleanup, deadline validation, TRX projection, and gate execution."""

import contextlib
from http.server import BaseHTTPRequestHandler, HTTPServer
import importlib.util
import io
import json
import os
from pathlib import Path
import tempfile
import threading
import unittest
from unittest.mock import patch
import urllib.parse

REPO_ROOT = Path(__file__).resolve().parents[2]
HOOK = REPO_ROOT / ".github/actions/nightly/run-recovery.py"
_SPEC = importlib.util.spec_from_file_location("run_recovery", HOOK)
assert _SPEC is not None and _SPEC.loader is not None
RECOVERY = importlib.util.module_from_spec(_SPEC)
_SPEC.loader.exec_module(RECOVERY)


def start_fake_docker(mode: str, expected_scope: list[str], calls: list[tuple[str, str]]) -> tuple[HTTPServer, str]:
    removed = {"done": False}

    class DockerHandler(BaseHTTPRequestHandler):
        def do_GET(self):  # noqa: N802
            parsed = urllib.parse.urlsplit(self.path)
            calls.append(("GET", parsed.path))
            params = urllib.parse.parse_qs(parsed.query)
            filters = json.loads(params["filters"][0])
            expected_labels = [
                f"io.hexalith.chatbot-live.scope={expected_scope[0]}",
                "io.hexalith.chatbot-live.role=fixture-redis",
            ]
            if filters.get("label") != expected_labels:
                self.send_response(400)
                self.end_headers()
                self.wfile.write(b"unexpected filter")
                return
            if mode == "bad-id":
                payload = [{"Id": "--all"}]
            elif mode != "clean" and (mode == "remaining" or not removed["done"]):
                payload = [{"Id": "a" * 64}]
            else:
                payload = []
            self.send_response(200)
            self.send_header("Content-Type", "application/json")
            self.end_headers()
            self.wfile.write(json.dumps(payload).encode("utf-8"))

        def do_DELETE(self):  # noqa: N802
            calls.append(("DELETE", self.path))
            if self.path != f"/containers/{'a' * 64}?force=true":
                self.send_response(400)
                self.end_headers()
                return
            if mode == "cleanup-error":
                self.send_response(500)
                self.end_headers()
                self.wfile.write(b"remove failed")
                return
            removed["done"] = True
            self.send_response(204)
            self.end_headers()

        def log_message(self, format, *args):  # noqa: A002
            pass

    server = HTTPServer(("127.0.0.1", 0), DockerHandler)
    thread = threading.Thread(target=server.serve_forever, daemon=True)
    thread.start()
    return server, f"tcp://127.0.0.1:{server.server_port}"


class RunRecoveryTests(unittest.TestCase):
    def test_cleanup_is_scoped_and_preserves_producer_failure(self):
        for mode in ("killed", "clean", "bad-id", "cleanup-error", "remaining"):
            with self.subTest(mode=mode), tempfile.TemporaryDirectory() as directory:
                root = Path(directory)
                calls: list[tuple[str, str]] = []
                observed_scope: list[str] = [""]
                server, docker_host = start_fake_docker(mode, observed_scope, calls)
                try:
                    self.write_shim(root, "git", "#!/usr/bin/env bash\nprintf '%040d\\n' 1\n")
                    self.write_shim(root, "dotnet", """#!/usr/bin/env python3
import os, sys
from pathlib import Path
args = sys.argv[1:]
assert args[:2] == ["test", "--project"]
if args[2].endswith("/Hexalith.ChatBot.RecoveryGate.Tests.csproj"):
    sys.exit(0)
assert os.environ["TMPDIR"] == os.environ["TMP"] == os.environ["TEMP"]
assert os.environ["HEXALITH_CHATBOT_RECOVERY_WORKFLOW_TIMEOUT_MINUTES"] == os.environ["EXPECTED_DEADLINE"]
Path(os.environ["FIXTURE_ROOT"], "scope").write_text(os.environ["TMPDIR"], encoding="utf-8")
sys.exit(7 if os.environ["RECOVERY_TEST_MODE"] == "clean" else 137)
""")
                    github_output = root / "github-output"
                    env = dict(
                        os.environ,
                        RUNNER_TEMP=directory,
                        FIXTURE_ROOT=directory,
                        GITHUB_OUTPUT=str(github_output),
                        DOCKER_HOST=docker_host,
                        RECOVERY_TEST_MODE=mode,
                        PATH=f"{directory}{os.pathsep}{os.environ['PATH']}",
                    )
                    env.pop("HEXALITH_CHATBOT_RECOVERY_WORKFLOW_TIMEOUT_MINUTES", None)
                    env["EXPECTED_DEADLINE"] = "250"
                    if mode == "clean":
                        env["EXPECTED_DEADLINE"] = "230"
                        env["HEXALITH_CHATBOT_RECOVERY_WORKFLOW_TIMEOUT_MINUTES"] = "230"

                    def run_with_scope_capture():
                        orig_cleanup = RECOVERY.cleanup_producer_redis

                        def wrapped_cleanup(producer_tmp, log_path, host=None):
                            observed_scope[0] = str(producer_tmp)
                            return orig_cleanup(producer_tmp, log_path, host)

                        with (
                            patch.dict(os.environ, env, clear=True),
                            patch.object(RECOVERY, "utc_weekday", return_value=7),
                            patch.object(RECOVERY, "cleanup_producer_redis", side_effect=wrapped_cleanup),
                            contextlib.chdir(root),
                            contextlib.redirect_stdout(io.StringIO()),
                            contextlib.redirect_stderr(io.StringIO()),
                        ):
                            return RECOVERY.main()

                    exit_code = run_with_scope_capture()
                    self.assertEqual(exit_code, 1)
                    (decision,) = root.glob("TestResults/nightly-recovery.*/decision.json")
                    status = json.loads(decision.read_text(encoding="utf-8"))
                    self.assertEqual(status["producerExit"], 7 if mode == "clean" else 137)
                    self.assertEqual(status["cleanupExit"], {
                        "killed": 0, "clean": 0, "bad-id": 1, "cleanup-error": 1, "remaining": 1,
                    }[mode])
                    self.assertIn(f"bundle_dir={decision.parent}\n", github_output.read_text(encoding="utf-8"))
                    scope = Path((root / "scope").read_text(encoding="utf-8"))
                    self.assertEqual(scope.name, "tmp")
                    self.assertEqual(scope.parent.parent, root.resolve())
                    self.assertEqual([method for method, _ in calls], {
                        "killed": ["GET", "DELETE", "GET"],
                        "clean": ["GET"],
                        "bad-id": ["GET"],
                        "cleanup-error": ["GET", "DELETE"],
                        "remaining": ["GET", "DELETE", "GET"],
                    }[mode])
                finally:
                    server.shutdown()
                    server.server_close()

    def test_rejects_invalid_deadlines_before_preparing_the_producer(self):
        for deadline in ("", "0", "025", "229", "251", "280", "300", "9999999999", "1+1"):
            with self.subTest(deadline=deadline), tempfile.TemporaryDirectory() as directory:
                root = Path(directory)
                stderr = io.StringIO()
                with (
                    patch.dict(os.environ, {
                        "RUNNER_TEMP": directory,
                        "HEXALITH_CHATBOT_RECOVERY_WORKFLOW_TIMEOUT_MINUTES": deadline,
                    }, clear=True),
                    patch.object(RECOVERY, "utc_weekday", return_value=7),
                    contextlib.chdir(root),
                    contextlib.redirect_stderr(stderr),
                ):
                    code = RECOVERY.main()
                self.assertEqual(code, 1)
                self.assertIn("integer from 230 through 250", stderr.getvalue())
                self.assertEqual(list(root.glob("chatbot-recovery.*")), [])
                self.assertFalse((root / "TestResults").exists())

    def test_skips_cleanly_on_non_sunday_utc(self):
        stdout = io.StringIO()
        with (
            patch.object(RECOVERY, "utc_weekday", return_value=3),
            contextlib.redirect_stdout(stdout),
        ):
            code = RECOVERY.main()
        self.assertEqual(code, 0)
        self.assertIn("Sunday UTC", stdout.getvalue())

    def test_runs_whole_projects_and_binds_the_retained_producer_identity(self):
        for mode in ("passed", "forged-display-name", "gate-failed"):
            with self.subTest(mode=mode), tempfile.TemporaryDirectory() as directory:
                root = Path(directory)
                calls: list[tuple[str, str]] = []
                observed_scope: list[str] = [""]
                server, docker_host = start_fake_docker("clean", observed_scope, calls)
                try:
                    self.write_shim(root, "git", "#!/usr/bin/env bash\nprintf '%040d\\n' 1\n")
                    self.write_shim(root, "dotnet", r'''#!/usr/bin/env python3
import os, sys
from pathlib import Path
from xml.etree import ElementTree as ET

args = sys.argv[1:]
assert args[:2] == ["test", "--project"]
project = args[2]
assert args[3:8] == ["--configuration", "Release", "--no-build",
                     "--no-restore", "--minimum-expected-tests"]
assert args[8] == "1"
mode = os.environ["RECOVERY_TEST_MODE"]
if project.endswith("/Hexalith.ChatBot.RecoveryGate.Tests.csproj"):
    assert len(args) == 9
    export = Path(os.environ["HEXALITH_CHATBOT_RECOVERY_EVIDENCE_DIR"])
    (export / "gate-ran").touch()
    sys.exit(9 if mode == "gate-failed" else 0)

assert project.endswith("/Hexalith.ChatBot.Recovery.Tests.csproj")
assert args[9] == "--results-directory"
assert args[11:] == ["--report-xunit-trx", "--report-xunit-trx-filename", "results.raw.trx"]
producer = "Hexalith.ChatBot.Recovery.Tests.LiveContinuityAspireE2eTests"
method = "LiveRecoveryValidationRunsAllThreeCoordinatorsAndPassesEvidenceGate"
run = ET.Element("TestRun", xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010")
definitions = ET.SubElement(run, "TestDefinitions")
definition = ET.SubElement(definitions, "UnitTest", id="producer-id")
ET.SubElement(definition, "TestMethod", className=producer,
              name="FakeMethod" if mode == "forged-display-name" else method)
results = ET.SubElement(run, "Results")
ET.SubElement(results, "UnitTestResult", testId="producer-id",
              testName=f"{producer}.{method}", outcome="Passed")
summary = ET.SubElement(run, "ResultSummary", outcome="Passed")
ET.SubElement(summary, "Counters", total="1", executed="1", passed="1")
ET.ElementTree(run).write(Path(args[10], "results.raw.trx"))
''')
                    orig_cleanup = RECOVERY.cleanup_producer_redis

                    def wrapped_cleanup(producer_tmp, log_path, host=None):
                        observed_scope[0] = str(producer_tmp)
                        return orig_cleanup(producer_tmp, log_path, host)

                    env = dict(
                        os.environ,
                        RUNNER_TEMP=directory,
                        DOCKER_HOST=docker_host,
                        RECOVERY_TEST_MODE=mode,
                        PATH=f"{directory}{os.pathsep}{os.environ['PATH']}",
                    )
                    with (
                        patch.dict(os.environ, env, clear=True),
                        patch.object(RECOVERY, "utc_weekday", return_value=7),
                        patch.object(RECOVERY, "cleanup_producer_redis", side_effect=wrapped_cleanup),
                        contextlib.chdir(root),
                        contextlib.redirect_stdout(io.StringIO()),
                        contextlib.redirect_stderr(io.StringIO()),
                    ):
                        exit_code = RECOVERY.main()

                    (decision,) = root.glob("TestResults/nightly-recovery.*/decision.json")
                    statuses = json.loads(decision.read_text(encoding="utf-8"))
                    self.assertEqual(exit_code, 0 if mode == "passed" else 1)
                    self.assertEqual(statuses["producerExit"], 0)
                    self.assertEqual(statuses["cleanupExit"], 0)
                    self.assertEqual(statuses["exportExit"], int(mode == "forged-display-name"))
                    self.assertEqual(statuses["gateExit"], 9 if mode == "gate-failed" else 0)
                    self.assertTrue((decision.parent / "gate-ran").is_file())
                    self.assertEqual((decision.parent / "results.trx").is_file(), mode != "forged-display-name")
                    self.assertFalse((root / "TestResults/chatbot-recovery-raw").exists())
                finally:
                    server.shutdown()
                    server.server_close()

    @staticmethod
    def write_shim(root, name, script):
        path = root / name
        path.write_text(script, encoding="utf-8")
        path.chmod(0o755)


if __name__ == "__main__":
    unittest.main()
