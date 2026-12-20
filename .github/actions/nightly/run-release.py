"""Run ChatBot's complete positive-state release test project and verify both methods passed."""

from __future__ import annotations

from pathlib import Path
import shutil
import signal
import subprocess
import sys
from xml.etree import ElementTree

NAMESPACE = {"trx": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}
TEST_CLASS = "Hexalith.ChatBot.Release.Tests.GovernedStateReleaseGateTests"
REQUIRED_METHODS = (
    "CommittedGovernedStateShouldPassM2StopShipSweepsInRealDaprTopology",
    "GovernedNoteShouldProjectIdenticalDurableEndStateRegardlessOfDeclaredOrigin",
)
RESULTS_DIR = Path("TestResults/chatbot-release")
# Keep the legacy 30-minute release allowance separate from recovery's timers.
# SIGINT gives the topology one minute to restore/close before the hard bound.
SOFT_TIMEOUT_SECONDS = 29 * 60
KILL_GRACE_SECONDS = 60


def verify_release_report(report_path: Path) -> None:
    """Require both positive-state release gate methods to pass exactly once."""
    report = ElementTree.parse(report_path)
    definitions = report.findall("./trx:TestDefinitions/trx:UnitTest", NAMESPACE)
    results = report.findall("./trx:Results/trx:UnitTestResult", NAMESPACE)
    for method in REQUIRED_METHODS:
        ids = [
            definition.get("id")
            for definition in definitions
            if definition.find(f"trx:TestMethod[@className='{TEST_CLASS}'][@name='{method}']", NAMESPACE) is not None
        ]
        outcomes = [result.get("outcome") for result in results if result.get("testId") in ids]
        if len(ids) != 1 or not ids[0] or outcomes != ["Passed"]:
            raise SystemExit(f"Required ChatBot release check did not pass exactly once: {method}")


def run_release_project(
    *,
    soft_timeout: float = SOFT_TIMEOUT_SECONDS,
    kill_grace: float = KILL_GRACE_SECONDS,
) -> int:
    """Execute the built Release.Tests project with a bounded SIGINT-then-SIGKILL deadline."""
    process = subprocess.Popen(
        [
            "dotnet",
            "test",
            "--project",
            "tests/Hexalith.ChatBot.Release.Tests/Hexalith.ChatBot.Release.Tests.csproj",
            "--configuration",
            "Release",
            "--no-build",
            "--no-restore",
            "--minimum-expected-tests",
            "2",
            "--results-directory",
            "TestResults/chatbot-release",
            "--report-xunit-trx",
            "--report-xunit-trx-filename",
            "release.trx",
        ],
    )
    try:
        return process.wait(timeout=soft_timeout)
    except subprocess.TimeoutExpired:
        process.send_signal(signal.SIGINT)
        try:
            process.wait(timeout=kill_grace)
        except subprocess.TimeoutExpired:
            process.kill()
            process.wait()
        return 124


def main() -> int:
    """Run Release.Tests inside a dedicated results directory and verify its TRX report."""
    shutil.rmtree(RESULTS_DIR, ignore_errors=True)
    RESULTS_DIR.mkdir(parents=True, exist_ok=True)
    try:
        exit_code = run_release_project()
        if exit_code != 0:
            return exit_code
        report_path = RESULTS_DIR / "release.trx"
        if not report_path.is_file():
            print(f"Required ChatBot release report was not produced: {report_path}", file=sys.stderr)
            return 1
        verify_release_report(report_path)
        return 0
    finally:
        shutil.rmtree(RESULTS_DIR, ignore_errors=True)


if __name__ == "__main__":
    raise SystemExit(main())
