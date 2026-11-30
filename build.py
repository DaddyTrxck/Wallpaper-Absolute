#!/usr/bin/env python3
"""Wallpaper Absolute — Beta 1 EXE builder.

Run from this folder on Windows 10/11:
    python build.py

The input folder contains only build.py, README.txt and Source/.
After a successful build, Wallpaper Absolute.exe is placed beside build.py.
No customer ZIP, Legal folder, logs folder, or persistent build-output folder is created.
"""

from __future__ import print_function
import argparse
import datetime
import hashlib
import json
import os
import platform
import shutil
import subprocess
import sys
import tempfile
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parent
SOURCE = ROOT / "Source"
ASSET_DIR = SOURCE / "Assets" / "Wallpapers"
PROJECT = SOURCE / "WallpaperStudio.csproj"
CATALOG = SOURCE / "Assets" / "WallpaperCatalog.v9.json"
PUBLIC_EXE = ROOT / "Wallpaper Absolute.exe"
EXPECTED_ASSETS = 130

ASCII_BANNER = r""" █     █░ ▄▄▄       ██▓     ██▓     ██▓███   ▄▄▄       ██▓███  ▓█████  ██▀███
▓█░ █ ░█░▒████▄    ▓██▒    ▓██▒    ██▓  ██▒▒████▄    ▓██░  ██▒▓█   ▀ ▓██ ▒ ██▒
▒█░ █ ░█ ▒██  ▀█▄  ▒██░    ▒██░    ▓██░ ██▓▒▒██  ▀█▄  ▓██░ ██▓▒▒███   ▓██ ░▄█ ▒
░█░ █ ░█ ░██▄▄▄▄██ ▒██░    ▒██░    ▒██▄█▓▒ ▒░██▄▄▄▄██ ▒██▄█▓▒ ▒▒▓█  ▄ ▒██▀▀█▄
░░██▒██▓  ▓█   ▓██▒░██████▒░██████▒▒██▒ ░  ░ ▓█   ▓██▒▒██▒ ░  ░░▒████▒░██▓ ▒██▒
░ ▓░▒ ▒   ▒▒   ▓▒█░░ ▒░▓  ░░ ▒░▓  ░▒▓▒░ ░  ░ ▒▒   ▓▒█░▒▓▒░ ░  ░░░ ▒░ ░░ ▒▓ ░▒▓░
  ▒ ░ ░    ▒   ▒▒ ░░ ░ ▒  ░░ ░ ▒  ░░▒ ░       ▒   ▒▒ ░░▒ ░      ░ ░  ░  ░▒ ░ ▒░
  ░   ░    ░   ▒     ░ ░     ░ ░   ░░         ░   ▒   ░░          ░     ░░   ░
    ░          ░  ░    ░  ░    ░  ░               ░  ░            ░  ░   ░

 ▄▄▄       ▄▄▄▄     ██████  ▒█████   ██▓     █    ██ ▄▄▄█████▓▓█████
▒████▄    ▓█████▄ ▒██    ▒ ▒██▒  ██▒▓██▒     ██  ▓██▒▓  ██▒ ▓▒▓█   ▀
▒██  ▀█▄  ▒██▒ ▄██░ ▓██▄   ▒██░  ██▒▒██░    ▓██  ▒██░▒ ▓██░ ▒░▒███
░██▄▄▄▄██ ▒██░█▀    ▒   ██▒▒██   ██░▒██░    ▓▓█  ░██░░ ▓██▓ ░ ▒▓█  ▄
 ▓█   ▓██▒░▓█  ▀█▓▒██████▒▒░ ████▓▒░░██████▒▒▒█████▓   ▒██▒ ░ ░▒████▒
 ▒▒   ▓▒█░░▒▓███▀▒▒ ▒▓▒ ▒ ░░ ▒░▒░▒░ ░ ▒░▓  ░░▒▓▒ ▒ ▒   ▒ ░░   ░░ ▒░ ░
  ▒   ▒▒ ░▒░▒   ░ ░ ░▒  ░ ░  ░ ▒ ▒░ ░ ░ ▒  ░░░▒░ ░ ░     ░     ░ ░  ░
  ░   ▒    ░    ░ ░  ░  ░  ░ ░ ░ ▒    ░ ░    ░░░ ░ ░   ░         ░
      ░  ░ ░            ░      ░ ░      ░  ░   ░                 ░  ░
                ░"""

COLORS = [(197, 97, 255), (156, 75, 230), (111, 58, 190), (70, 42, 138), (10, 17, 72)]
RIGHT_EDGE_PURPLE = (31, 19, 88)


def enable_ansi():
    if os.name != "nt":
        return True
    try:
        import ctypes
        kernel32 = ctypes.windll.kernel32
        handle = kernel32.GetStdHandle(-11)
        mode = ctypes.c_uint()
        if kernel32.GetConsoleMode(handle, ctypes.byref(mode)):
            return bool(kernel32.SetConsoleMode(handle, mode.value | 0x0004))
    except Exception:
        pass
    return False


ANSI = enable_ansi()
try:
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8", errors="replace")
except Exception:
    pass


def colorize(text, color):
    if not ANSI:
        return text
    return "\033[38;2;{};{};{}m{}\033[0m".format(color[0], color[1], color[2], text)


def rgb_at(position, total):
    if total <= 1:
        base = COLORS[0]
    else:
        scaled = (position / float(total - 1)) * (len(COLORS) - 1)
        idx = min(int(scaled), len(COLORS) - 2)
        frac = scaled - idx
        a, b = COLORS[idx], COLORS[idx + 1]
        base = tuple(int(a[i] + (b[i] - a[i]) * frac) for i in range(3))
    if total > 1:
        progress = position / float(total - 1)
        edge_mix = max(0.0, min(1.0, (progress - 0.82) / 0.18)) * 0.78
        base = tuple(int(base[i] * (1.0 - edge_mix) + RIGHT_EDGE_PURPLE[i] * edge_mix) for i in range(3))
    return base


def gradient_text(text):
    out = []
    visible = max(1, len(text))
    for i, ch in enumerate(text):
        out.append(ch if ch == " " else colorize(ch, rgb_at(i, visible)))
    return "".join(out)


def print_banner():
    print()
    for line in ASCII_BANNER.splitlines():
        print(gradient_text(line) if line else "")
    print()


def status(message):
    print(gradient_text("  " + message), flush=True)


def pause_two_seconds():
    time.sleep(2.0)


def sha256_file(path):
    digest = hashlib.sha256()
    with Path(path).open("rb") as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(block)
    return digest.hexdigest()


def verify_catalog():
    if not PROJECT.is_file():
        raise RuntimeError("Source/WallpaperStudio.csproj is missing.")
    if not CATALOG.is_file():
        raise RuntimeError("The official wallpaper catalogue is missing.")
    catalog = json.loads(CATALOG.read_text(encoding="utf-8-sig"))
    items = catalog.get("items", [])
    if len(items) != EXPECTED_ASSETS:
        raise RuntimeError("Expected {} catalog records; found {}.".format(EXPECTED_ASSETS, len(items)))
    allowed_categories = {"Nature", "People", "Coding", "Gaming", "Places", "Animals"}
    seen = set()
    errors = []
    for index, item in enumerate(items, start=1):
        resource = item.get("resource", "")
        extension = Path(resource).suffix.lower()
        expected_resource = "Wallpaper-{:03d}{}".format(index, extension)
        if resource != expected_resource:
            errors.append("Wallpaper resource names must follow the catalogue sequence. Expected {} but found {}.".format(expected_resource, resource))
        path = ASSET_DIR / resource
        if not path.is_file():
            errors.append("Missing asset: " + resource)
            continue
        if resource in seen:
            errors.append("Duplicate catalogue resource: " + resource)
        seen.add(resource)
        if sha256_file(path).lower() != str(item.get("sha256", "")).lower():
            errors.append("SHA-256 mismatch: " + resource)
        if item.get("category") not in allowed_categories:
            errors.append("Invalid category: {} ({})".format(resource, item.get("category")))
    if errors:
        raise RuntimeError("Wallpaper catalogue verification failed:\n - " + "\n - ".join(errors[:20]))
    actual_files = [p for p in ASSET_DIR.iterdir() if p.is_file() and p.suffix.lower() in (".jpg", ".jpeg", ".png")]
    if len(actual_files) != EXPECTED_ASSETS:
        raise RuntimeError("Expected {} official wallpaper files; found {}.".format(EXPECTED_ASSETS, len(actual_files)))
    if len(seen) != len(actual_files):
        raise RuntimeError("Some official wallpaper files are not represented in the catalogue.")
    return catalog


def find_dotnet():
    candidate = shutil.which("dotnet")
    if candidate:
        return candidate
    roots = []
    for env in ("ProgramFiles", "ProgramW6432", "ProgramFiles(x86)"):
        value = os.environ.get(env)
        if value:
            roots.append(Path(value) / "dotnet" / "dotnet.exe")
    local = os.environ.get("LOCALAPPDATA")
    if local:
        roots.append(Path(local) / "Microsoft" / "dotnet" / "dotnet.exe")
    for path in roots:
        if path.is_file():
            return str(path)
    return None


def run_build_command(command, cwd, label):
    print(gradient_text("  " + label + "..."), flush=True)
    try:
        completed = subprocess.run(
            [str(value) for value in command],
            cwd=str(cwd),
            stdout=subprocess.PIPE,
            stderr=subprocess.STDOUT,
            universal_newlines=True,
            encoding="utf-8",
            errors="replace",
            shell=False,
            check=False,
        )
    except OSError as exc:
        raise RuntimeError("Could not start {}: {}".format(label, exc))
    if completed.returncode != 0:
        print()
        print(gradient_text("  {} failed (exit code {}). Compiler output:".format(label, completed.returncode)))
        output = completed.stdout or "(The command produced no output.)"
        lines = output.splitlines()
        for line in lines[-70:]:
            print(line)
        raise RuntimeError("{} failed with exit code {}.".format(label, completed.returncode))
    return completed.stdout or ""


def is_valid_windows_executable(path):
    path = Path(path)
    if not path.is_file() or path.stat().st_size < 100000:
        return False
    with path.open("rb") as stream:
        if stream.read(2) != b"MZ":
            return False
        stream.seek(0x3C)
        raw = stream.read(4)
        if len(raw) != 4:
            return False
        pe_offset = int.from_bytes(raw, "little")
        stream.seek(pe_offset)
        return stream.read(4) == b"PE\0\0"


def cleanup_build_artifacts():
    # Keep the supplied Source tree source-only, even after success or failure.
    for path in (SOURCE / "bin", SOURCE / "obj"):
        if path.exists():
            shutil.rmtree(path, ignore_errors=True)
    for path in (SOURCE / ".vs", SOURCE / "TestResults"):
        if path.exists():
            shutil.rmtree(path, ignore_errors=True)


def self_test():
    catalog = verify_catalog()
    assert len(catalog["items"]) == EXPECTED_ASSETS
    assert (SOURCE / "Assets" / "Logo.png").is_file()
    assert (SOURCE / "Assets" / "WallpaperStudio.ico").is_file()
    assert (SOURCE / "Assets" / "Splash.png").is_file()
    assert (ROOT / "README.txt").is_file()
    assert not (ROOT / "Legal").exists(), "Legal folder must not be part of this builder package."
    assert not (ROOT / "logs").exists(), "Logs folder must not be part of this builder package."
    assert "1.0.0-beta.1" in (SOURCE / "WallpaperStudio.csproj").read_text(encoding="utf-8")
    required_top_level = {"build.py", "README.txt", "Source"}
    allowed_top_level = required_top_level | {"Wallpaper Absolute.exe"}
    actual_top_level = {p.name for p in ROOT.iterdir() if p.name != "__pycache__"}
    if not required_top_level.issubset(actual_top_level) or not actual_top_level.issubset(allowed_top_level):
        raise RuntimeError("Builder folder may contain only build.py, README.txt, Source/ and the generated Wallpaper Absolute.exe. Found: {}".format(sorted(actual_top_level)))
    existing_exe = ROOT / "Wallpaper Absolute.exe"
    if existing_exe.exists() and not is_valid_windows_executable(existing_exe):
        raise RuntimeError("The existing Wallpaper Absolute.exe is not a valid Windows executable.")
    if (SOURCE / "bin").exists() or (SOURCE / "obj").exists():
        raise RuntimeError("Source contains generated build output; remove Source/bin and Source/obj first.")
    print("SELF-TEST PASSED")
    print("Official wallpaper catalogue: {} verified assets".format(len(catalog["items"])))
    print("Exactly six categories: Nature, People, Coding, Gaming, Places, Animals")
    print("Logo PNG, ICO and splash assets present")
    print("Builder root contains only build.py, README.txt and Source/")
    print("No Legal folder, logs folder, customer ZIP or build-output directory")
    print("After a successful build, only Wallpaper Absolute.exe is added at the root")
    return 0


def main():
    parser = argparse.ArgumentParser(description="Build Wallpaper Absolute Beta 1 on Windows 10/11.")
    parser.add_argument("--self-test", action="store_true", help="Validate the source and builder layout without compiling WPF.")
    args = parser.parse_args()
    if args.self_test:
        return self_test()

    print_banner()
    status("Thanks for using Wallpaper Absolute!")
    pause_two_seconds()
    status("We are preparing the application now...")
    pause_two_seconds()

    if os.name != "nt":
        status("The executable must be built on Windows 10 or Windows 11. Use --self-test for source validation.")
        return 2
    if sys.version_info < (3, 8):
        status("Python 3.8 or newer is required.")
        return 3

    if not (ROOT / "README.txt").is_file() or not SOURCE.is_dir():
        status("The builder requires README.txt and Source/ beside build.py.")
        return 4

    # Remove an older EXE up front so a failed build cannot leave a stale file
    # that looks like this run succeeded.
    if PUBLIC_EXE.exists():
        PUBLIC_EXE.unlink()

    dotnet = find_dotnet()
    if not dotnet:
        status(".NET SDK was not found. Install a supported .NET SDK and try again.")
        return 5

    build_succeeded = False
    try:
        status("Checking the official wallpaper collection...")
        catalog = verify_catalog()
        status("Verified {} official wallpapers.".format(len(catalog["items"])))
        pause_two_seconds()

        version = subprocess.run([dotnet, "--version"], stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                                  universal_newlines=True, encoding="utf-8", errors="replace", check=False)
        if version.returncode != 0:
            raise RuntimeError("The .NET SDK could not report its version.")
        status("Preparing the Windows build tools...")
        pause_two_seconds()

        restore = [dotnet, "restore", str(PROJECT), "--verbosity", "minimal"]
        run_build_command(restore, SOURCE, "Restoring build requirements")
        assets_file = SOURCE / "obj" / "project.assets.json"
        if not assets_file.is_file():
            raise RuntimeError("NuGet restore did not create Source/obj/project.assets.json.")

        status("Creating your executable...")
        build = [dotnet, "build", str(PROJECT), "--configuration", "Release", "--no-restore",
                 "--no-incremental", "--verbosity", "minimal", "-p:Platform=AnyCPU"]
        run_build_command(build, SOURCE, "Compiling Wallpaper Absolute")

        compiled_exe = SOURCE / "bin" / "Release" / "net48" / "WallpaperStudio.exe"
        if not is_valid_windows_executable(compiled_exe):
            raise RuntimeError("Compilation ended, but the resulting Windows executable failed PE/size verification.")

        compiled_hash = sha256_file(compiled_exe)
        shutil.copy2(compiled_exe, PUBLIC_EXE)
        if not is_valid_windows_executable(PUBLIC_EXE) or sha256_file(PUBLIC_EXE) != compiled_hash:
            raise RuntimeError("The executable copied beside build.py failed verification.")
        build_succeeded = True
        status("The executable was built and verified successfully.")
        pause_two_seconds()
        status("EXE delivered, enjoy our app!")
        status("More to come soon. Questions? Message x1.0x on Discord.")
        print()
        print(gradient_text("  Your executable: " + str(PUBLIC_EXE)))
        print(gradient_text("  Size: {:,} bytes".format(PUBLIC_EXE.stat().st_size)))
        print(gradient_text("  SHA-256: " + compiled_hash))
        print()
        return 0
    except KeyboardInterrupt:
        status("Build cancelled. No delivery message was shown.")
        return 130
    except Exception as exc:
        print()
        status("We couldn't finish the executable: " + str(exc))
        status("No EXE delivery message was shown because verification did not complete.")
        return 1
    finally:
        cleanup_build_artifacts()
        # No build logs, logs directory, customer ZIP or temporary staging remains.


if __name__ == "__main__":
    sys.exit(main())
