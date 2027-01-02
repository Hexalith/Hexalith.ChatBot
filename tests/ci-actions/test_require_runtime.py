"""Exercise runner-specific Playwright Chromium resolution, manifest writing, and GITHUB_OUTPUT exports."""

import contextlib
import io
import json
import os
from pathlib import Path
import runpy
import shlex
import subprocess
import tempfile
import unittest
from unittest.mock import patch

REPO_ROOT = Path(__file__).resolve().parents[2]
RUNTIME = runpy.run_path(str(REPO_ROOT / ".github/actions/after-unit-tests/require-runtime.py"))


class RequireRuntimeTests(unittest.TestCase):
    def test_resolves_playwright_chromium_from_manifest_and_browser_cache(self):
        cases = (
            ("Linux", "x86_64", "chrome-linux64/chrome"),
            ("Linux", "aarch64", "chrome-linux/chrome"),
            ("Darwin", "arm64", "chrome-mac-arm64/Google Chrome for Testing.app/Contents/MacOS/Google Chrome for Testing"),
            ("Windows", "AMD64", "chrome-win64/chrome.exe"),
        )
        for system, architecture, relative_binary in cases:
            with self.subTest(system=system, architecture=architecture), tempfile.TemporaryDirectory() as directory:
                root = Path(directory)
                driver = root / ".playwright"
                manifest = driver / "package/browsers.json"
                manifest.parent.mkdir(parents=True)
                manifest.write_text(json.dumps({
                    "browsers": [{"name": "chromium", "revision": "1255"}],
                }), encoding="utf-8")
                cache = root / "browsers"
                expected = cache / "chromium-1255" / relative_binary
                expected.parent.mkdir(parents=True)
                expected.write_text("#!/bin/sh\n", encoding="utf-8")
                expected.chmod(0o755)
                with patch.dict(os.environ, {"PLAYWRIGHT_BROWSERS_PATH": str(cache)}, clear=True):
                    resolved = RUNTIME["playwright_chromium_executable"](driver, system, architecture)
                self.assertEqual(resolved, expected.resolve())

    def test_rejects_non_executable_or_missing_playwright_chromium(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            driver = root / ".playwright"
            manifest = driver / "package/browsers.json"
            manifest.parent.mkdir(parents=True)
            manifest.write_text(json.dumps({
                "browsers": [{"name": "chromium", "revision": "1255"}],
            }), encoding="utf-8")
            cache = root / "browsers"
            with patch.dict(os.environ, {"PLAYWRIGHT_BROWSERS_PATH": str(cache)}, clear=True):
                with self.assertRaises(FileNotFoundError):
                    RUNTIME["playwright_chromium_executable"](driver, "Linux", "x86_64")

            binary = cache / "chromium-1255/chrome-linux64/chrome"
            binary.parent.mkdir(parents=True)
            binary.write_text("not executable", encoding="utf-8")
            binary.chmod(0o644)
            with patch.dict(os.environ, {"PLAYWRIGHT_BROWSERS_PATH": str(cache)}, clear=True):
                with self.assertRaises(PermissionError):
                    RUNTIME["playwright_chromium_executable"](driver, "Linux", "x86_64")

    def test_writes_runtime_manifest_and_github_output_or_shell_exports(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            tool_root = root / "published tooling"
            tool_root.mkdir()
            (tool_root / "Hexalith.Builds.Tooling.dll").touch()

            catalog = root / "references/Hexalith.Builds/Props/Directory.Packages.props"
            catalog.parent.mkdir(parents=True)
            catalog.write_text("<Project />\n", encoding="utf-8")

            manifest = root / "tests/Hexalith.ChatBot.IntegrationTests/bin/Release/net11.0/.playwright/package/browsers.json"
            manifest.parent.mkdir(parents=True)
            manifest.write_text(json.dumps({
                "browsers": [{"name": "chromium", "revision": "1255"}],
            }), encoding="utf-8")

            cache = root / "browser-cache"
            chromium = cache / "chromium-1255/chrome-linux64/chrome"
            chromium.parent.mkdir(parents=True)
            chromium.write_text("#!/bin/sh\n", encoding="utf-8")
            chromium.chmod(0o755)

            output_file = root / "github-output"
            for extra_env in ({"GITHUB_OUTPUT": str(output_file)}, {}):
                env = {"PLAYWRIGHT_BROWSERS_PATH": str(cache), **extra_env}
                results = [
                    subprocess.CompletedProcess([], 0, stdout=None),
                    subprocess.CompletedProcess([], 0, stdout=None),
                    subprocess.CompletedProcess([], 0, stdout=str(tool_root) + "\n"),
                ]
                stdout = io.StringIO()
                with (
                    patch.dict(os.environ, env, clear=True),
                    patch("platform.system", return_value="Linux"),
                    patch("platform.machine", return_value="x86_64"),
                    patch("subprocess.run", side_effect=results),
                    contextlib.chdir(root),
                    contextlib.redirect_stdout(stdout),
                ):
                    RUNTIME["main"]()

                recorded = json.loads((root / "TestResults/chatbot-runtime.json").read_text(encoding="utf-8"))
                self.assertEqual(recorded["CHROME_EXECUTABLE_PATH"], str(chromium.resolve()))
                self.assertEqual(recorded["HexalithBuildsPublishedToolRoot"], str(tool_root))
                self.assertEqual(recorded["Hexalith1BuildPackageProps"], str(catalog.resolve()))
                self.assertEqual(recorded["Hexalith2BuildPackageProps"], str(catalog.resolve()))

                if extra_env:
                    content = output_file.read_text(encoding="utf-8")
                    self.assertIn(f"chrome_executable_path={chromium.resolve()}\n", content)
                    self.assertIn(f"published_tool_root={tool_root}\n", content)
                    self.assertIn(f"catalog_package_props={catalog.resolve()}\n", content)
                    self.assertEqual(stdout.getvalue(), "")
                else:
                    exports = [shlex.split(line) for line in stdout.getvalue().splitlines()]
                    self.assertIn(["export", f"CHROME_EXECUTABLE_PATH={chromium.resolve()}"], exports)
                    self.assertIn(["export", "HEXALITH_CHATBOT_TIER3_REQUIRED=1"], exports)

    def test_no_browser_flag_skips_playwright_resolution_and_omits_chrome_path(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            tool_root = root / "published tooling"
            tool_root.mkdir()
            (tool_root / "Hexalith.Builds.Tooling.dll").touch()

            catalog = root / "references/Hexalith.Builds/Props/Directory.Packages.props"
            catalog.parent.mkdir(parents=True)
            catalog.write_text("<Project />\n", encoding="utf-8")

            output_file = root / "github-output"
            for extra_env in ({"GITHUB_OUTPUT": str(output_file)}, {}):
                results = [
                    subprocess.CompletedProcess([], 0, stdout=None),
                    subprocess.CompletedProcess([], 0, stdout=None),
                    subprocess.CompletedProcess([], 0, stdout=str(tool_root) + "\n"),
                ]
                stdout = io.StringIO()
                with (
                    patch.dict(os.environ, extra_env, clear=True),
                    patch("subprocess.run", side_effect=results),
                    contextlib.chdir(root),
                    contextlib.redirect_stdout(stdout),
                ):
                    RUNTIME["main"](["--no-browser"])

                recorded = json.loads((root / "TestResults/chatbot-runtime.json").read_text(encoding="utf-8"))
                self.assertNotIn("CHROME_EXECUTABLE_PATH", recorded)
                self.assertEqual(recorded["HexalithBuildsPublishedToolRoot"], str(tool_root))
                self.assertEqual(recorded["Hexalith1BuildPackageProps"], str(catalog.resolve()))
                self.assertEqual(recorded["Hexalith2BuildPackageProps"], str(catalog.resolve()))

                if extra_env:
                    content = output_file.read_text(encoding="utf-8")
                    self.assertNotIn("chrome_executable_path=", content)
                    self.assertIn(f"published_tool_root={tool_root}\n", content)
                    self.assertIn(f"catalog_package_props={catalog.resolve()}\n", content)
                    self.assertEqual(stdout.getvalue(), "")
                else:
                    exports = [shlex.split(line) for line in stdout.getvalue().splitlines()]
                    self.assertFalse(any(entry[1].startswith("CHROME_EXECUTABLE_PATH=") for entry in exports))
                    self.assertIn(["export", "HEXALITH_CHATBOT_TIER3_REQUIRED=1"], exports)


if __name__ == "__main__":
    unittest.main()
