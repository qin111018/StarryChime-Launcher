"""One-shot build of the Starry Chime installer.

Steps:
  1. Publish the WinUI launcher as a self-contained win-x64 folder.
  2. Zip that folder into .artifacts/payload.zip (pdb/xml dropped).
  3. Publish the setup wizard, which embeds the payload.
  4. Copy the resulting single-file setup exe to the repo root.

Usage: python -B scripts/build-installer.py [--skip-publish]
"""

import argparse
import os
import shutil
import subprocess
import sys
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
ARTIFACTS = ROOT / ".artifacts"
PAYLOAD = ARTIFACTS / "payload.zip"
PUBLISH = ARTIFACTS / "winui-publish"
SETUP_OUT = ARTIFACTS / "setup"
SETUP_PROJECT = ROOT / "installer" / "StarryChimeSetup" / "StarryChimeSetup.csproj"
LAUNCHER_PROJECT = ROOT / "CMCLauncher.WinUI" / "CMCLauncher.WinUI.csproj"
SETUP_NAME = "星空长鸣启动器-安装包.exe"


def run(*args: str) -> None:
    print("+", " ".join(args), flush=True)
    subprocess.run(args, cwd=ROOT, check=True)


def publish_launcher() -> None:
    if PUBLISH.exists():
        shutil.rmtree(PUBLISH)
    run(
        "dotnet",
        "publish",
        str(LAUNCHER_PROJECT),
        "-c",
        "Release",
        "-r",
        "win-x64",
        "--self-contained",
        "true",
        "-p:WindowsAppSDKSelfContained=true",
        "-p:WindowsPackageType=None",
        "-p:SeedMapLibrary=",
        "-p:Platform=x64",
        "-o",
        str(PUBLISH),
    )


def pack_payload() -> None:
    if not PUBLISH.is_dir():
        raise SystemExit("Launcher publish folder is missing; run without --skip-publish first.")
    ARTIFACTS.mkdir(parents=True, exist_ok=True)
    count = 0
    with zipfile.ZipFile(PAYLOAD, "w", zipfile.ZIP_DEFLATED, compresslevel=6) as archive:
        for path in sorted(PUBLISH.rglob("*")):
            if not path.is_file() or path.suffix.lower() in {".pdb", ".xml"}:
                continue
            archive.write(path, path.relative_to(PUBLISH).as_posix())
            count += 1
    print(f"payload: {count} files, {PAYLOAD.stat().st_size / 1048576:.1f} MB")


def publish_setup() -> Path:
    if SETUP_OUT.exists():
        shutil.rmtree(SETUP_OUT)
    run(
        "dotnet",
        "publish",
        str(SETUP_PROJECT),
        "-c",
        "Release",
        "-o",
        str(SETUP_OUT),
        f"-p:PayloadZip={PAYLOAD}",
    )
    exe = SETUP_OUT / SETUP_NAME
    if not exe.is_file():
        raise SystemExit("Setup executable was not produced.")
    return exe


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--skip-publish", action="store_true", help="reuse the existing publish folder")
    options = parser.parse_args()
    if not options.skip_publish:
        publish_launcher()
    pack_payload()
    exe = publish_setup()
    target = ROOT / SETUP_NAME
    shutil.copy2(exe, target)
    print(f"installer: {target} ({target.stat().st_size / 1048576:.1f} MB)")
    return 0


if __name__ == "__main__":
    sys.exit(main())
