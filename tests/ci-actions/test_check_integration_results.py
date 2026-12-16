"""Exercise ChatBot's unexpected-skip policy against shared TRX fixtures."""

import contextlib
import hashlib
import io
import json
from pathlib import Path
import runpy
import tempfile
import unittest
from xml.etree import ElementTree as ET

REPO_ROOT = Path(__file__).resolve().parents[2]
POLICY = runpy.run_path(str(REPO_ROOT / ".github/actions/after-integration-tests/check-integration-results.py"))
INTEGRATION = POLICY["INTEGRATION"]
BROWSER = POLICY["BROWSER"]
UNIT = "tests/Unit.Tests/Unit.Tests.csproj"


class CheckIntegrationResultsTests(unittest.TestCase):
    def write_report(self, root, manual="default", ordinary="Passed", complete=True, affected=INTEGRATION):
        reports = root / "TestResults/shared-ci"
        for stage, projects in (("unit", [UNIT]), ("integration", [INTEGRATION, BROWSER])):
            entries = []
            for index, project in enumerate(projects):
                report = reports / f"{stage}-abc/{index}/results.trx"
                report.parent.mkdir(parents=True)
                namespace = POLICY["NAMESPACE"]["trx"]
                run = ET.Element("TestRun", {"xmlns": namespace})
                results = ET.SubElement(run, "Results")
                definitions = ET.SubElement(run, "TestDefinitions")
                cases = [("required", ordinary if project == affected else "Passed", ("ordinary.Tests", "Required"))]
                contract = POLICY["MANUAL_TESTS"].get(project)
                if contract is not None:
                    identity, unexecuted = contract
                    outcome = manual if project == affected and manual != "default" else unexecuted
                    cases.append(("manual", outcome, identity))
                for identity, outcome, (classname, method) in cases:
                    if outcome is None:
                        continue
                    test = ET.SubElement(definitions, "UnitTest", {"id": identity})
                    ET.SubElement(test, "TestMethod", {"className": classname, "name": method})
                    ET.SubElement(results, "UnitTestResult", {
                        "testId": identity, "testName": method, "outcome": outcome,
                    })
                report.write_bytes(ET.tostring(run))
                relative = report.relative_to(root).as_posix()
                entries.append({
                    "project": project,
                    "paths": [relative],
                    "sha256": {relative: hashlib.sha256(report.read_bytes()).hexdigest()},
                })
            (reports / f"{stage}.json").write_text(json.dumps({
                "complete": complete,
                "projects": projects,
                "results": entries,
            }))
        return reports / "integration-abc/0/results.trx"

    def test_only_the_two_existing_manual_tests_may_be_unexecuted(self):
        for project in (INTEGRATION, BROWSER):
            identity, unexecuted = POLICY["MANUAL_TESTS"][project]
            for outcome in ("Passed", unexecuted):
                with self.subTest(project=project, outcome=outcome), tempfile.TemporaryDirectory() as scratch:
                    root = Path(scratch)
                    self.write_report(root, affected=project, manual=outcome)
                    output = io.StringIO()
                    with contextlib.redirect_stdout(output):
                        POLICY["check_results"](root)
                    name = ".".join(identity)
                    self.assertEqual(name in output.getvalue(), outcome == unexecuted)

    def test_other_skips_in_any_stage_are_rejected(self):
        for project in (UNIT, INTEGRATION, BROWSER):
            with self.subTest(project=project), tempfile.TemporaryDirectory() as scratch:
                root = Path(scratch)
                self.write_report(root, affected=project, ordinary="NotExecuted")
                with contextlib.redirect_stdout(io.StringIO()), self.assertRaisesRegex(ValueError, "Unexpected test outcome"):
                    POLICY["check_results"](root)

    def test_missing_manual_test_or_incomplete_suite_is_rejected(self):
        for scenario in ({"manual": None}, {"manual": "NotRunnable"}, {"complete": False}):
            with self.subTest(scenario=scenario), tempfile.TemporaryDirectory() as scratch:
                root = Path(scratch)
                self.write_report(root, **scenario)
                with self.assertRaises(ValueError):
                    POLICY["check_results"](root)

    def test_report_digest_must_match(self):
        with tempfile.TemporaryDirectory() as scratch:
            root = Path(scratch)
            report = self.write_report(root)
            with report.open("ab") as stream:
                stream.write(b"\n")
            with self.assertRaisesRegex(ValueError, "does not match"):
                POLICY["check_results"](root)


if __name__ == "__main__":
    unittest.main()
