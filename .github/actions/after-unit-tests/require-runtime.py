"""Require the shared environment and record fail-closed live ChatBot prerequisites."""

from __future__ import annotations

import argparse
import json
import os
from pathlib import Path
import platform
import shlex
import subprocess
import sys

RUNTIME_MANIFEST = Path("TestResults/chatbot-runtime.json")
PLAYWRIGHT_DRIVER = Path("tests/Hexalith.ChatBot.IntegrationTests/bin/Release/net11.0/.playwright")
CATALOG_PROPS = Path("references/Hexalith.Builds/Props/Directory.Packages.props")
LITERAL_SETTINGS = {
    "HEXALITH_CHATBOT_TIER3": "1",
    "HEXALITH_CHATBOT_TIER3_REQUIRED": "1",
    "Configuration": "Release",
    "UseHexalithProjectReferences": "false",
    "HexalithEventStoreFromSource": "false",
    "ShouldUnsetParentConfigurationAndPlatform": "false",
}


def playwright_browsers_root(driver: Path, system: str) -> Path:
    """Resolve Playwright's browser cache directory for the host platform."""
    configured = os.environ.get("PLAYWRIGHT_BROWSERS_PATH")
    if configured == "0":
        return driver / ".local-browsers"
    if configured:
        return Path(configured)
    home = Path.home()
    if system == "Darwin":
        return home / "Library/Caches/ms-playwright"
    if system == "Windows":
        local_app_data = os.environ.get("LOCALAPPDATA")
        base = Path(local_app_data) if local_app_data else home / "AppData/Local"
        return base / "ms-playwright"
    xdg_cache = os.environ.get("XDG_CACHE_HOME")
    base = Path(xdg_cache) if xdg_cache else home / ".cache"
    return base / "ms-playwright"


def playwright_chromium_executable(driver: Path, system: str, architecture: str) -> Path:
    """Resolve the installed Playwright Chromium binary from the prepared browsers.json manifest."""
    manifest_path = driver / "package/browsers.json"
    if not manifest_path.is_file():
        raise FileNotFoundError(f"Prepared Playwright manifest is missing: {manifest_path}")
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    browsers = manifest.get("browsers")
    if not isinstance(browsers, list):
        raise ValueError("Prepared Playwright manifest has no browsers list")
    entry = next((item for item in browsers if isinstance(item, dict) and item.get("name") == "chromium"), None)
    if entry is None:
        raise ValueError("Prepared Playwright manifest has no chromium entry")
    revision = entry.get("revision")
    if not isinstance(revision, str) or not revision:
        raise ValueError("Prepared Playwright manifest has no chromium revision")

    browser_dir = playwright_browsers_root(driver, system) / f"chromium-{revision}"
    arch = architecture.lower()
    if system == "Linux":
        candidates = (
            ("chrome-linux64/chrome", "chrome-linux/chrome")
            if arch in {"x86_64", "amd64"}
            else ("chrome-linux/chrome", "chrome-linux64/chrome")
        )
    elif system == "Darwin":
        candidates = (
            (
                "chrome-mac-arm64/Google Chrome for Testing.app/Contents/MacOS/Google Chrome for Testing",
                "chrome-mac/Chromium.app/Contents/MacOS/Chromium",
                "chrome-mac-x64/Google Chrome for Testing.app/Contents/MacOS/Google Chrome for Testing",
            )
            if arch in {"arm64", "aarch64"}
            else (
                "chrome-mac-x64/Google Chrome for Testing.app/Contents/MacOS/Google Chrome for Testing",
                "chrome-mac/Chromium.app/Contents/MacOS/Chromium",
                "chrome-mac-arm64/Google Chrome for Testing.app/Contents/MacOS/Google Chrome for Testing",
            )
        )
    elif system == "Windows":
        candidates = ("chrome-win64/chrome.exe", "chrome-win/chrome.exe")
    else:
        raise ValueError(f"Unsupported platform for Playwright Chromium resolution: {system} {architecture}")

    for relative in candidates:
        candidate = browser_dir / relative
        if candidate.is_file():
            if system != "Windows" and not os.access(candidate, os.X_OK):
                raise PermissionError(f"Prepared Playwright Chromium is not executable: {candidate}")
            return candidate.resolve()
    raise FileNotFoundError(f"Required Playwright Chromium revision {revision} is unavailable under {browser_dir}")


def validate_single_line(name: str, value: str) -> str:
    """Reject empty or multiline paths before recording or exporting them."""
    if not value or "\n" in value or "\r" in value:
        raise ValueError(f"Resolved {name} must be a non-empty single-line value")
    return value


def parse_args(argv: list[str]) -> argparse.Namespace:
    """Parse CLI arguments for runtime prerequisite verification."""
    parser = argparse.ArgumentParser(
        description="Verify existing live ChatBot prerequisites without installing tools.",
    )
    parser.add_argument(
        "--no-browser",
        action="store_true",
        help="Skip Playwright Chromium verification for non-browser lanes.",
    )
    return parser.parse_args(argv)


def main(argv: list[str] | None = None) -> None:
    """Verify existing tools without rebuilding or installing an environment."""
    args = parse_args([] if argv is None else argv)
    subprocess.run(["docker", "info"], check=True, stdout=subprocess.DEVNULL)
    subprocess.run(["dapr", "--version"], check=True, stdout=sys.stderr)

    browser: str | None = None
    if not args.no_browser:
        browser = validate_single_line(
            "CHROME_EXECUTABLE_PATH",
            str(playwright_chromium_executable(PLAYWRIGHT_DRIVER, platform.system(), platform.machine())),
        )
    tool_root = validate_single_line(
        "HexalithBuildsPublishedToolRoot",
        subprocess.run(
            [
                "dotnet",
                "msbuild",
                "src/Hexalith.ChatBot.AppHost/Hexalith.ChatBot.AppHost.csproj",
                "-p:Configuration=Release",
                "-p:UseHexalithProjectReferences=false",
                "-getProperty:_ChatBotPublishedToolRoot",
            ],
            check=True,
            capture_output=True,
            text=True,
        ).stdout.strip(),
    )
    if not (Path(tool_root) / "Hexalith.Builds.Tooling.dll").is_file():
        raise FileNotFoundError("The manifest-pinned published composition tool was not restored")
    if not CATALOG_PROPS.is_file():
        raise FileNotFoundError(f"Builds package catalog is missing: {CATALOG_PROPS}")
    catalog_props = validate_single_line("Hexalith1BuildPackageProps", str(CATALOG_PROPS.resolve()))

    dynamic_settings: dict[str, str] = {}
    if browser is not None:
        dynamic_settings["CHROME_EXECUTABLE_PATH"] = browser
    dynamic_settings.update({
        "HexalithBuildsPublishedToolRoot": tool_root,
        "Hexalith1BuildPackageProps": catalog_props,
        "Hexalith2BuildPackageProps": catalog_props,
    })
    RUNTIME_MANIFEST.parent.mkdir(parents=True, exist_ok=True)
    RUNTIME_MANIFEST.write_text(json.dumps(dynamic_settings, indent=2) + "\n", encoding="utf-8")

    github_output = os.environ.get("GITHUB_OUTPUT")
    if github_output:
        with Path(github_output).open("a", encoding="utf-8") as stream:
            if browser is not None:
                stream.write(f"chrome_executable_path={browser}\n")
            stream.write(f"published_tool_root={tool_root}\n")
            stream.write(f"catalog_package_props={catalog_props}\n")
    else:
        all_settings = {**LITERAL_SETTINGS, **dynamic_settings}
        for key, value in all_settings.items():
            print(f"export {key}={shlex.quote(value)}")


if __name__ == "__main__":
    main(sys.argv[1:])
