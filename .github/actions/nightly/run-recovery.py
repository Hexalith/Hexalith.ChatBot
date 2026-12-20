"""Run ChatBot's weekly Sunday destructive recovery sweep, cleanup, export, and replay gate."""

from __future__ import annotations

from datetime import datetime, timezone
import http.client
import json
import os
from pathlib import Path
import re
import shutil
import signal
import socket
import subprocess
import sys
import tempfile
import urllib.parse
from xml.etree import ElementTree as ET

RAW_RESULTS_DIR = Path("TestResults/chatbot-recovery-raw")
DEFAULT_DOCKER_HOST = "unix:///var/run/docker.sock"
TRX_NAMESPACE = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"
PRODUCER_CLASS = "Hexalith.ChatBot.Recovery.Tests.LiveContinuityAspireE2eTests"
PRODUCER_METHOD = "LiveRecoveryValidationRunsAllThreeCoordinatorsAndPassesEvidenceGate"
ALLOWED_OUTCOMES = frozenset({"Passed", "Failed", "NotExecuted", "Aborted", "Timeout"})
CONTAINER_ID_RE = re.compile(r"^[0-9a-f]{64}$")
DEADLINE_RE = re.compile(r"^[1-9][0-9]{2}$")
# Recovery's finally blocks run at the 250-minute in-process deadline, before
# SIGINT at 280 minutes and the 300-minute step limit. The registered job needs
# the separately released 360-minute allowance; do not enable against 45 minutes.
PRODUCER_SIGINT_SECONDS = 16800
PRODUCER_SIGINT_GRACE_SECONDS = 15 * 60
PRODUCER_HARD_LIMIT_SECONDS = 300 * 60
PRODUCER_TERM_GRACE_SECONDS = 60
GATE_TIMEOUT_SECONDS = 3 * 60
GATE_KILL_GRACE_SECONDS = 10


class UnixHTTPConnection(http.client.HTTPConnection):
    """HTTP/1.1 connection over a local Docker Engine Unix domain socket."""

    def __init__(self, socket_path: str, timeout: float = 15.0) -> None:
        super().__init__("localhost", timeout=timeout)
        self._socket_path = socket_path

    def connect(self) -> None:
        sock = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
        sock.settimeout(self.timeout)
        sock.connect(self._socket_path)
        self.sock = sock


def utc_weekday() -> int:
    """Return the ISO UTC weekday (1=Monday .. 7=Sunday)."""
    return datetime.now(timezone.utc).isoweekday()


def parse_deadline(raw: str | None) -> str:
    """Validate HEXALITH_CHATBOT_RECOVERY_WORKFLOW_TIMEOUT_MINUTES in [230, 250]."""
    value = "250" if raw is None else raw
    if DEADLINE_RE.fullmatch(value) is None or not (230 <= int(value) <= 250):
        raise ValueError(
            "HEXALITH_CHATBOT_RECOVERY_WORKFLOW_TIMEOUT_MINUTES must be an integer "
            "from 230 through 250 for nightly recovery."
        )
    return value


def resolve_docker_host() -> str:
    """Resolve the active Docker daemon endpoint from DOCKER_HOST or docker context."""
    configured = os.environ.get("DOCKER_HOST")
    if configured:
        return configured
    probe = subprocess.run(
        ["docker", "context", "inspect", "--format", "{{.Endpoints.docker.Host}}"],
        check=False,
        capture_output=True,
        text=True,
        timeout=15,
    )
    endpoint = probe.stdout.strip() if probe.returncode == 0 else ""
    return endpoint or DEFAULT_DOCKER_HOST


def docker_request(docker_host: str, method: str, path: str, *, timeout: float = 15.0) -> tuple[int, bytes]:
    """Send one HTTP request to the local Docker Engine API."""
    parsed = urllib.parse.urlsplit(docker_host)
    if parsed.scheme == "unix":
        connection: http.client.HTTPConnection = UnixHTTPConnection(parsed.path, timeout=timeout)
    elif parsed.scheme in {"tcp", "http"}:
        host = parsed.hostname or "127.0.0.1"
        port = parsed.port or 2375
        connection = http.client.HTTPConnection(host, port, timeout=timeout)
    else:
        raise ValueError(f"Unsupported Docker host scheme: {docker_host}")

    try:
        connection.request(method, path)
        response = connection.getresponse()
        return response.status, response.read()
    finally:
        connection.close()


def list_scoped_redis_containers(docker_host: str, producer_tmp: Path) -> list[str]:
    """List container IDs matching this producer's unique scope and fixture-redis role labels."""
    filters = {
        "label": [
            f"io.hexalith.chatbot-live.scope={producer_tmp}",
            "io.hexalith.chatbot-live.role=fixture-redis",
        ],
    }
    query = urllib.parse.urlencode({"all": "true", "filters": json.dumps(filters)})
    status, body = docker_request(docker_host, "GET", f"/containers/json?{query}", timeout=15.0)
    if status != 200:
        detail = body.decode("utf-8", errors="replace").strip()
        raise RuntimeError(f"Docker container list failed with HTTP {status}: {detail}")
    entries = json.loads(body.decode("utf-8"))
    if not isinstance(entries, list):
        raise RuntimeError("Docker returned a non-list container inventory.")
    ids: list[str] = []
    for entry in entries:
        container_id = entry.get("Id") if isinstance(entry, dict) else None
        if not isinstance(container_id, str) or CONTAINER_ID_RE.fullmatch(container_id) is None:
            raise ValueError("Docker returned an invalid ChatBot live-catalog container ID.")
        ids.append(container_id)
    return ids


def cleanup_producer_redis(producer_tmp: Path, log_path: Path, docker_host: str | None = None) -> int:
    """Force-remove any lingering Redis containers labeled with this producer's temp scope."""
    with log_path.open("w", encoding="utf-8") as log:
        try:
            endpoint = docker_host or resolve_docker_host()
            owned_ids = list_scoped_redis_containers(endpoint, producer_tmp)
            if not owned_ids:
                return 0
            for container_id in owned_ids:
                status, body = docker_request(
                    endpoint,
                    "DELETE",
                    f"/containers/{container_id}?force=true",
                    timeout=15.0,
                )
                if status not in {204, 404}:
                    detail = body.decode("utf-8", errors="replace").strip()
                    print(f"Failed to remove container {container_id} (HTTP {status}): {detail}", file=log)
                    return 1
            remaining = list_scoped_redis_containers(endpoint, producer_tmp)
            if remaining:
                print(f"Scoped Redis containers remained after cleanup: {remaining}", file=log)
                return 1
            return 0
        except Exception as error:  # noqa: BLE001
            print(f"{error}", file=log)
            return 1


def project_recovery_trx(source: Path, destination: Path) -> None:
    """Project raw recovery TRX to only the bound test identity and counters."""
    bound_test = f"{PRODUCER_CLASS}.{PRODUCER_METHOD}"
    ET.register_namespace("", TRX_NAMESPACE)

    def tag(name: str) -> str:
        return f"{{{TRX_NAMESPACE}}}{name}"

    if source.stat().st_size > 64 * 1024 * 1024:
        raise ValueError("Recovery test output exceeded the retention size bound.")
    raw = ET.parse(source).getroot()
    results = raw.findall(f"./{tag('Results')}/{tag('UnitTestResult')}")
    definitions = raw.findall(f"./{tag('TestDefinitions')}/{tag('UnitTest')}")
    ids = [
        definition.get("id")
        for definition in definitions
        if definition.find(f"{tag('TestMethod')}[@className='{PRODUCER_CLASS}'][@name='{PRODUCER_METHOD}']")
        is not None
    ]
    summary = raw.find(tag("ResultSummary"))
    counters = None if summary is None else summary.find(tag("Counters"))
    if (
        raw.tag != tag("TestRun")
        or len(results) != 1
        or len(ids) != 1
        or not ids[0]
        or results[0].get("testId") != ids[0]
        or summary is None
        or counters is None
    ):
        raise ValueError("Recovery test output did not identify the single expected test.")
    outcome = results[0].get("outcome")
    if outcome not in ALLOWED_OUTCOMES:
        raise ValueError("Recovery test output used an unknown outcome.")
    projected = ET.Element(tag("TestRun"), {"name": "ChatBot live recovery"})
    ET.SubElement(
        ET.SubElement(projected, tag("Results")),
        tag("UnitTestResult"),
        {"testName": bound_test, "outcome": outcome},
    )
    retained_summary = ET.SubElement(projected, tag("ResultSummary"), {"outcome": outcome})
    names = ("total", "executed", "passed", "failed", "notExecuted")
    values = {key: counters.get(key, "0") for key in names}
    if any(value not in {"0", "1"} for value in values.values()) or values["total"] != "1":
        raise ValueError("Recovery test output did not contain one test's counters.")
    ET.SubElement(retained_summary, tag("Counters"), values)
    ET.ElementTree(projected).write(destination, encoding="utf-8", xml_declaration=True)


def run_producer(
    producer_root: Path,
    producer_tmp: Path,
    deadline: str,
    *,
    sigint_seconds: float = PRODUCER_SIGINT_SECONDS,
    sigint_grace: float = PRODUCER_SIGINT_GRACE_SECONDS,
    hard_limit_seconds: float = PRODUCER_HARD_LIMIT_SECONDS,
    term_grace: float = PRODUCER_TERM_GRACE_SECONDS,
) -> int:
    """Run Recovery.Tests with the staged 280m SIGINT and 300m SIGTERM/SIGKILL bounds."""
    producer_env = dict(
        os.environ,
        TMPDIR=str(producer_tmp),
        TMP=str(producer_tmp),
        TEMP=str(producer_tmp),
        HEXALITH_CHATBOT_RECOVERY_WORKFLOW_TIMEOUT_MINUTES=deadline,
        HEXALITH_CHATBOT_RECOVERY_EVIDENCE_ARTIFACT="live-recovery-validation-evidence",
        HEXALITH_CHATBOT_RECOVERY_PRODUCER_ROOT=str(producer_root / "live-recovery"),
        HEXALITH_CHATBOT_RECOVERY_RETENTION_FAILURE_DIR=str(producer_root / "retention-failures"),
    )
    with (producer_root / "producer.log").open("wb") as log:
        process = subprocess.Popen(
            [
                "dotnet",
                "test",
                "--project",
                "tests/Hexalith.ChatBot.Recovery.Tests/Hexalith.ChatBot.Recovery.Tests.csproj",
                "--configuration",
                "Release",
                "--no-build",
                "--no-restore",
                "--minimum-expected-tests",
                "1",
                "--results-directory",
                "TestResults/chatbot-recovery-raw",
                "--report-xunit-trx",
                "--report-xunit-trx-filename",
                "results.raw.trx",
            ],
            env=producer_env,
            stdout=log,
            stderr=subprocess.STDOUT,
        )
        try:
            return process.wait(timeout=sigint_seconds)
        except subprocess.TimeoutExpired:
            process.send_signal(signal.SIGINT)
            remaining_until_hard = max(0.0, hard_limit_seconds - sigint_seconds)
            try:
                process.wait(timeout=min(sigint_grace, remaining_until_hard))
                return 124
            except subprocess.TimeoutExpired:
                if sigint_grace <= remaining_until_hard:
                    process.kill()
                    process.wait()
                    return 137
                process.send_signal(signal.SIGTERM)
                try:
                    process.wait(timeout=term_grace)
                except subprocess.TimeoutExpired:
                    process.kill()
                    process.wait()
                return 137


def run_gate(
    producer_root: Path,
    artifact_root: Path,
    required_commit: str,
    *,
    timeout_seconds: float = GATE_TIMEOUT_SECONDS,
    kill_grace: float = GATE_KILL_GRACE_SECONDS,
) -> int:
    """Run RecoveryGate.Tests in a fresh process with pinned release policy."""
    gate_env = dict(
        os.environ,
        HEXALITH_CHATBOT_RECOVERY_EVIDENCE_DIR=str(artifact_root),
        HEXALITH_CHATBOT_RECOVERY_EXPECTED_DATASETS="recovery-baseline",
        HEXALITH_CHATBOT_RECOVERY_MAX_EVIDENCE_AGE_HOURS="192",
        HEXALITH_CHATBOT_RECOVERY_EXPECTED_DATASET_VERSION="v1",
        HEXALITH_CHATBOT_RECOVERY_MINIMUM_DATASET_VOLUME="6",
        HEXALITH_CHATBOT_RECOVERY_MAX_MEASURABLE_CEILING_SECONDS="180",
        HEXALITH_CHATBOT_RECOVERY_REQUIRED_COMMIT=required_commit,
    )
    with (producer_root / "gate.log").open("wb") as log:
        process = subprocess.Popen(
            [
                "dotnet",
                "test",
                "--project",
                "tests/Hexalith.ChatBot.RecoveryGate.Tests/Hexalith.ChatBot.RecoveryGate.Tests.csproj",
                "--configuration",
                "Release",
                "--no-build",
                "--no-restore",
                "--minimum-expected-tests",
                "1",
            ],
            env=gate_env,
            stdout=log,
            stderr=subprocess.STDOUT,
        )
        try:
            return process.wait(timeout=timeout_seconds)
        except subprocess.TimeoutExpired:
            process.send_signal(signal.SIGTERM)
            try:
                process.wait(timeout=kill_grace)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait()
            return 124


def main() -> int:
    """Run weekly Sunday recovery validation, cleanup, export, and replay verification."""
    # The legacy recovery schedule ran on Sunday UTC. Central nightly invokes this
    # hook daily; keep the destructive product sweep weekly without filtering tests.
    weekday = utc_weekday()
    if weekday not in range(1, 8):
        print("Unable to determine the UTC recovery weekday.", file=sys.stderr)
        return 1
    if weekday != 7:
        print("Weekly ChatBot recovery is due on Sunday UTC.")
        return 0

    try:
        deadline = parse_deadline(os.environ.get("HEXALITH_CHATBOT_RECOVERY_WORKFLOW_TIMEOUT_MINUTES"))
    except ValueError as error:
        print(str(error), file=sys.stderr)
        return 1

    raw_runner_temp = os.environ.get("RUNNER_TEMP")
    if not raw_runner_temp:
        print("The prepared nightly runner must provide RUNNER_TEMP", file=sys.stderr)
        return 1
    runner_temp = Path(raw_runner_temp).resolve()
    producer_root = Path(tempfile.mkdtemp(prefix="chatbot-recovery.", dir=runner_temp))
    exit_code = 1
    try:
        producer_tmp = producer_root / "tmp"
        producer_tmp.mkdir(mode=0o700)
        os.chmod(producer_tmp, 0o700)

        results_parent = Path.cwd() / "TestResults"
        results_parent.mkdir(parents=True, exist_ok=True)
        artifact_root = Path(tempfile.mkdtemp(prefix="nightly-recovery.", dir=results_parent))

        github_output = os.environ.get("GITHUB_OUTPUT")
        if github_output:
            with Path(github_output).open("a", encoding="utf-8") as stream:
                stream.write(f"bundle_dir={artifact_root}\n")

        required_commit = subprocess.run(
            ["git", "rev-parse", "--verify", "HEAD"],
            check=True,
            capture_output=True,
            text=True,
        ).stdout.strip()

        shutil.rmtree(RAW_RESULTS_DIR, ignore_errors=True)
        RAW_RESULTS_DIR.mkdir(parents=True, exist_ok=True)
        producer_status = run_producer(producer_root, producer_tmp, deadline)

        # The producer can be killed before LiveCatalogFixture.DisposeAsync runs. Its Redis
        # container is labeled with the .NET temporary path, which is unique to this producer.
        cleanup_status = cleanup_producer_redis(producer_tmp, producer_root / "cleanup.log")

        # Export the producer's evidence even when the sweep fails. An early failure can leave
        # either input directory absent, which must reach the gate as missing evidence.
        export_status = 0
        for name in ("live-recovery", "retention-failures"):
            source_dir = producer_root / name
            if source_dir.is_dir():
                try:
                    shutil.copytree(source_dir, artifact_root / name)
                except OSError:
                    export_status = 1

        raw_trx = RAW_RESULTS_DIR / "results.raw.trx"
        if raw_trx.is_file() and raw_trx.stat().st_size > 0:
            try:
                project_recovery_trx(raw_trx, artifact_root / "results.trx")
            except Exception as error:  # noqa: BLE001
                print(str(error), file=sys.stderr)
                export_status = 1
        elif producer_status == 0:
            export_status = 1
        shutil.rmtree(RAW_RESULTS_DIR, ignore_errors=True)

        print(f"Retained ChatBot recovery evidence at {artifact_root}")

        # The gate reads the exported copy in a new process with the release policy pinned
        # here instead of inheriting policy from the producing run.
        gate_status = run_gate(producer_root, artifact_root, required_commit)

        decision = {
            "producerExit": producer_status,
            "cleanupExit": cleanup_status,
            "exportExit": export_status,
            "gateExit": gate_status,
        }
        (artifact_root / "decision.json").write_text(json.dumps(decision, separators=(",", ":")) + "\n", encoding="utf-8")

        if producer_status or cleanup_status or export_status or gate_status:
            print(
                f"ChatBot recovery validation failed. Producer={producer_status} "
                f"Cleanup={cleanup_status} Export={export_status} Gate={gate_status}",
                file=sys.stderr,
            )
            exit_code = 1
        else:
            exit_code = 0
        return exit_code
    finally:
        shutil.rmtree(RAW_RESULTS_DIR, ignore_errors=True)
        if exit_code == 0:
            shutil.rmtree(producer_root, ignore_errors=True)


if __name__ == "__main__":
    raise SystemExit(main())
