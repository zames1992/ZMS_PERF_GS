"""Build the two private environments from the installer's verified download cache."""
import argparse
import hashlib
import json
import os
from pathlib import Path, PureWindowsPath
import re
import shutil
import stat
import subprocess
import sys
import tarfile
import zipfile


HERE = Path(__file__).resolve().parent
TARGETS = {"viewer", "inference"}
CHUNK = 1024 * 1024


def archive_parts(name):
    if "\\" in name or name.startswith("/"):
        raise ValueError(f"Unexpected archive path: {name}")
    parts = tuple(piece for piece in name.rstrip("/").split("/") if piece != ".")
    for piece in parts:
        if (not piece or piece == ".." or piece.endswith((".", " "))
                or any(ord(c) < 32 or c in '<>:"|?*' for c in piece)
                or PureWindowsPath(piece).is_reserved()):
            raise ValueError(f"Unexpected archive path: {name}")
    return parts


def disk_path(path):
    # Use extended paths during extraction, including on older Windows systems.
    if os.name != "nt":
        return path
    normal = str(path.absolute())
    if normal.startswith("\\\\?\\"):
        return normal
    if normal.startswith("\\\\"):
        return "\\\\?\\UNC\\" + normal[2:]
    return "\\\\?\\" + normal


def write_member(directory, parts, source):
    target = directory.joinpath(*parts)
    os.makedirs(disk_path(target.parent), exist_ok=True)
    with open(disk_path(target), "xb") as output:
        shutil.copyfileobj(source, output, CHUNK)


def verify(stream, entry):
    if os.fstat(stream.fileno()).st_size != entry["size"]:
        raise ValueError(f"Incomplete download: {entry['file']}")
    digest = hashlib.sha256()
    for block in iter(lambda: stream.read(CHUNK), b""):
        digest.update(block)
    if digest.hexdigest() != entry["sha256"]:
        raise ValueError(f"Checksum mismatch: {entry['file']}")
    stream.seek(0)


def python_member(parts):
    # The upstream install_only_stripped archive has one python/ root.
    if not parts or parts[0] != "python" or len(parts) < 2:
        return ()
    parts = parts[1:]
    if len(parts) == 1:
        root_files = {"python.exe", "pythonw.exe", "python3.dll", "python310.dll", "license.txt"}
        name = parts[0].lower()
        return parts if name in root_files or re.fullmatch(r"vcruntime[\w]+\.dll", name) else ()
    top = parts[0].lower()
    if top not in {"lib", "dlls", "licenses"}:
        return ()
    if top == "lib" and parts[1].lower() in {
        "site-packages", "test", "tkinter", "idlelib", "ensurepip", "turtledemo", "venv",
    }:
        return ()
    return parts


def antlr_member(parts):
    # The published 4.9.3 sdist is Python-only. Avoid invoking its setup.py.
    if not parts or parts[0] != "antlr4-python3-runtime-4.9.3":
        return ()
    if parts[1:3] == ("src", "antlr4"):
        return parts[2:]
    if parts[1:] == ("PKG-INFO",):
        return ("antlr4_python3_runtime-4.9.3.dist-info", "METADATA")
    return ()


def unpack_tar(stream, destination, member_path):
    with tarfile.open(fileobj=stream, mode="r|gz") as archive:
        for entry in archive:
            parts = member_path(archive_parts(entry.name))
            if not parts or entry.isdir() or "__pycache__" in parts:
                continue
            if not entry.isfile():
                raise ValueError(f"Unsupported tar entry: {entry.name}")
            with archive.extractfile(entry) as source:
                write_member(destination, parts, source)


def wheel_parts(parts):
    if parts[0].endswith(".data"):
        if len(parts) < 3:
            return ()
        scheme = parts[1]
        if scheme in ("purelib", "platlib"):
            return parts[2:]
        if scheme in ("headers", "scripts", "data"):
            # The desktop code imports libraries directly. No distribution in
            # this lock uses data-scheme files at run time.
            return ()
        raise ValueError(f"Unknown wheel layout: {scheme}")
    if parts[:2] in {("torch", "include"), ("torch", "share")} or (
        parts[:2] == ("torch", "lib") and parts[-1].lower().endswith(".lib")
    ):
        return ()
    return parts


def unpack_wheel(stream, destination):
    with zipfile.ZipFile(stream) as archive:
        for entry in archive.infolist():
            parts = archive_parts(entry.filename)
            if not parts or entry.is_dir():
                continue
            if stat.S_ISLNK(entry.external_attr >> 16):
                raise ValueError(f"Unsupported wheel entry: {entry.filename}")
            parts = wheel_parts(parts)
            if parts:
                with archive.open(entry) as source:
                    write_member(destination, parts, source)


def configure(runtime):
    viewer = runtime / "viewer"
    viewer_lib = viewer / "Lib"
    viewer_lib.mkdir(exist_ok=True)
    shutil.copyfile(HERE / "sitecustomize.py", viewer_lib / "sitecustomize.py")
    (viewer / "python312._pth").write_text(
        "python312.zip\n.\nLib\nLib/site-packages\n../../engine/src\n../../app\nimport site\n",
        encoding="ascii",
    )
    (runtime / "inference/python310._pth").write_text(
        ".\nLib\nDLLs\nLib/site-packages\n../../app\n", encoding="ascii"
    )


def check_imports(runtime):
    checks = {
        "inference": (
            "import sys, torch, torchvision, cv2, scipy, sklearn, hydra, antlr4; "
            "from safetensors.torch import load_file; "
            "assert sys.version_info[:3] == (3,10,22); "
            "assert torch.__version__ == '2.8.0+cu128' and torch.version.cuda == '12.8'; "
            "assert torchvision.__version__ == '0.23.0+cu128'; "
            "assert callable(torchvision.ops.nms)"
        ),
        "viewer": (
            "import sys, slangpy, numpy, cv2, scipy, plyfile; from PIL import Image; "
            "assert sys.version_info[:3] == (3,12,9)"
        ),
    }
    for target, code in checks.items():
        print(f"Checking {target} libraries...", flush=True)
        subprocess.run(
            [str(runtime / target / "python.exe"), "-I", "-B", "-c", code],
            check=True,
            cwd=runtime / target,
        )


def prepare(stage, cache):
    runtime = stage.resolve(strict=True) / "runtime"
    cache = cache.resolve(strict=True)
    manifest = json.loads((HERE / "runtime-lock.json").read_text(encoding="utf-8-sig"))
    entries = manifest["artifacts"]
    if manifest["schema"] != 1:
        raise ValueError("Unsupported runtime manifest.")
    # CPython comes first. Python's own site-packages is intentionally omitted.
    kinds = {"bootstrap": 0, "python-tar": 1, "antlr-sdist": 2, "wheel": 3}
    for entry in sorted(entries, key=lambda item: kinds[item["kind"]]):
        kind = entry["kind"]
        if kind == "bootstrap":
            continue
        cache_name = entry["file"]
        if archive_parts(cache_name) != (cache_name,) or not set(entry["targets"]) <= TARGETS:
            raise ValueError("Invalid runtime manifest entry.")
        print(f"Preparing {entry['id']}...", flush=True)
        with open(disk_path(cache / cache_name), "rb") as stream:
            verify(stream, entry)
            for target in entry["targets"]:
                stream.seek(0)
                if kind == "python-tar":
                    unpack_tar(stream, runtime / target, python_member)
                else:
                    site = runtime / target / "Lib/site-packages"
                    if kind == "antlr-sdist":
                        unpack_tar(stream, site, antlr_member)
                    else:
                        unpack_wheel(stream, site)
    configure(runtime)
    check_imports(runtime)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--stage", type=Path, required=True)
    parser.add_argument("--cache", type=Path, required=True)
    args = parser.parse_args()
    prepare(args.stage, args.cache)
