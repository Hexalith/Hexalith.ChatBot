"""Reject unexpected skips in ChatBot's shared CI test reports."""

import hashlib
import json
from pathlib import Path
from xml.etree import ElementTree as ET


INTEGRATION = "tests/Hexalith.ChatBot.IntegrationTests/Hexalith.ChatBot.IntegrationTests.csproj"
BROWSER = "tests/Hexalith.ChatBot.UI.E2E.Tests/Hexalith.ChatBot.UI.E2E.Tests.csproj"
MANUAL_TESTS = {
    INTEGRATION: (
        (
            "Hexalith.ChatBot.IntegrationTests.PolicyIsolation.PolicyRefusalPreflightTests",
            "MissingProofMustRefuseBothRealPrincipalsWithoutNativeMutation",
        ),
        "NotExecuted",
    ),
    BROWSER: (
        (
            "Hexalith.ChatBot.UI.E2E.Tests.Confidential.ConfidentialHostQualificationTests",
            "AuthenticatedMountAndLiveRefusalsAsync",
        ),
        "NotRunnable",  # xUnit TRX uses this outcome for a non-selected Explicit test.
    ),
}
NAMESPACE = {"trx": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}
MAX_BYTES = 64 * 1024 * 1024


def checked_bytes(path):
    if any(entry.is_symlink() for entry in (path, *path.parents)) or not path.is_file():
        raise ValueError(f"Expected a regular shared CI result file: {path}")
    if not 0 < path.stat().st_size <= MAX_BYTES:
        raise ValueError(f"Shared CI result file is empty or oversized: {path}")
    return path.read_bytes()


def check_project(repository, reports, entry, manual):
    project = entry["project"]
    paths = [name for name in entry["paths"] if name.endswith(".trx")]
    if len(paths) != 1:
        raise ValueError(f"Expected one shared CI TRX for {project}.")
    path = repository / paths[0]
    if not path.resolve().is_relative_to(reports.resolve()):
        raise ValueError(f"TRX for {project} must be under the shared result directory.")
    data = checked_bytes(path)
    if hashlib.sha256(data).hexdigest() != entry["sha256"][paths[0]]:
        raise ValueError(f"TRX for {project} does not match the shared result index.")
    markup = data.replace(b"\0", b"").upper()
    if b"<!DOCTYPE" in markup or b"<!ENTITY" in markup:
        raise ValueError(f"Unexpected markup in TRX for {project}.")

    document = ET.fromstring(data)
    definitions = document.findall("./trx:TestDefinitions/trx:UnitTest", NAMESPACE)
    results = document.findall("./trx:Results/trx:UnitTestResult", NAMESPACE)
    observer = None
    if manual:
        identity, unexecuted = manual
        observers = []
        for definition in definitions:
            method = definition.find("trx:TestMethod", NAMESPACE)
            if method is not None and (method.get("className"), method.get("name")) == identity:
                observers.append(definition.get("id"))
        if len(observers) != 1 or not observers[0]:
            raise ValueError(f"{project} did not discover exactly one expected manual test.")
        observer = observers[0]
        observed = [result.get("outcome") for result in results if result.get("testId") == observer]
        if observed not in (["Passed"], [unexecuted]):
            raise ValueError(f"{project} did not report exactly one verifiable manual test result.")
        if observed == [unexecuted]:
            print(f"Unexecuted optional manual test: {'.'.join(identity)}")

    ordinary = [result for result in results if observer is None or result.get("testId") != observer]
    if not ordinary:
        raise ValueError(f"TRX for {project} contains no required test results.")
    for result in ordinary:
        if result.get("outcome") != "Passed":
            raise ValueError(f"Unexpected test outcome in {project}: {result.get('testName')!r} "
                             f"({result.get('outcome')!r}).")


def check_results(repository):
    reports = repository / "TestResults/shared-ci"
    for stage in ("unit", "integration"):
        state = json.loads(checked_bytes(reports / f"{stage}.json"))
        projects = state["projects"]
        entries = state["results"]
        if (state["complete"] is not True or not projects or len(set(projects)) != len(projects)
                or sorted(projects) != sorted(entry["project"] for entry in entries)):
            raise ValueError(f"Shared CI did not complete exactly one result per {stage} project.")
        if stage == "integration" and not set(MANUAL_TESTS).issubset(projects):
            raise ValueError("Shared CI did not report ordinary integration and browser projects.")
        for entry in entries:
            check_project(repository, reports, entry, MANUAL_TESTS.get(entry["project"]))


if __name__ == "__main__":
    try:
        check_results(Path.cwd())
    except (OSError, ValueError, KeyError, TypeError, ET.ParseError) as error:
        raise SystemExit(f"ChatBot CI test result policy failed: {error}") from error
