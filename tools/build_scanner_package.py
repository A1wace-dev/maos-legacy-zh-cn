from __future__ import annotations

import argparse
import hashlib
import json
import re
import shutil
import subprocess
import sys
import zipfile
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
DIST = ROOT / "dist"
BUILD_SCANNER_DIR = ROOT / "runtime_patch" / "build" / "scanner"
DEFAULT_DATA_DIR = DIST / "data" / "MaoLegacyZH"

PRIVATE_PATH_RE = re.compile(
    r"(?:C:\\Users\\|/home/antigravity|/Users/|[A-Za-z]:\\Games\\)",
    re.IGNORECASE,
)

EXPECTED_TOP_FILES = {
    "检测漏译.cmd",
    "扫描说明.txt",
    "manifest.json",
}

EXPECTED_SUPPORT_FILES = {
    "MaoLegacyZh.Scanner.exe",
    "Mono.Cecil.dll",
    "scan.ps1",
}

EXPECTED_DATA_FILES = {
    "strings.map",
    "fragments.map",
    "textassets.map",
}


def sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for chunk in iter(lambda: handle.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest().upper()


def run_step(cmd: list[str], label: str) -> None:
    print(f"[scanner-build] {label}: {' '.join(cmd)}")
    completed = subprocess.run(cmd, cwd=ROOT)
    if completed.returncode != 0:
        raise RuntimeError(f"{label} failed with exit code {completed.returncode}")


def build_components() -> Path:
    scanner_csproj = ROOT / "runtime_patch" / "MaoLegacyZh.Scanner" / "MaoLegacyZh.Scanner.csproj"
    run_step(
        ["dotnet", "build", str(scanner_csproj), "-c", "Release", "-o", str(BUILD_SCANNER_DIR)],
        "Build MaoLegacyZh.Scanner",
    )
    run_step(
        [sys.executable, str(ROOT / "tools" / "build_runtime_zh_data.py"), "--out-dir", str(DEFAULT_DATA_DIR)],
        "Build runtime Chinese reference maps",
    )
    return DEFAULT_DATA_DIR


def reset_stage(stage: Path) -> None:
    dist = DIST.resolve()
    resolved_stage = stage.resolve()
    if resolved_stage.parent != dist:
        raise RuntimeError(f"unsafe stage path: {resolved_stage}")
    DIST.mkdir(parents=True, exist_ok=True)
    if stage.exists():
        shutil.rmtree(stage)
    stage.mkdir()


def copy_scanner_files(stage: Path, data_source: Path) -> None:
    support = stage / "_MaoLegacyZhScanner"
    support.mkdir()
    shutil.copy2(BUILD_SCANNER_DIR / "MaoLegacyZh.Scanner.exe", support)
    shutil.copy2(BUILD_SCANNER_DIR / "Mono.Cecil.dll", support)
    shutil.copy2(ROOT / "tools" / "scanner" / "scan.ps1", support)

    data_target = stage / "MaoLegacyZH"
    data_target.mkdir()
    for name in sorted(EXPECTED_DATA_FILES):
        shutil.copy2(data_source / name, data_target / name)

    shutil.copy2(ROOT / "tools" / "scanner" / "检测漏译.cmd", stage)
    shutil.copy2(ROOT / "tools" / "scanner" / "扫描说明.txt", stage)


def write_manifest(stage: Path, version: str) -> None:
    files = []
    for path in sorted(item for item in stage.rglob("*") if item.is_file()):
        files.append(
            {
                "path": path.relative_to(stage).as_posix(),
                "size": path.stat().st_size,
                "sha256": sha256(path),
            }
        )
    manifest = {
        "tool": "MaoLegacyZh.Scanner",
        "version": version,
        "contains_game_assets": False,
        "files": files,
    }
    (stage / "manifest.json").write_text(
        json.dumps(manifest, ensure_ascii=False, indent=2) + "\n",
        encoding="utf-8",
    )


def verify_stage(stage: Path) -> None:
    top_files = {p.name for p in stage.iterdir() if p.is_file()}
    if top_files != EXPECTED_TOP_FILES:
        raise RuntimeError(f"unexpected top-level files: {sorted(top_files)}")

    support_files = {p.name for p in (stage / "_MaoLegacyZhScanner").iterdir() if p.is_file()}
    if support_files != EXPECTED_SUPPORT_FILES:
        raise RuntimeError(f"unexpected _MaoLegacyZhScanner files: {sorted(support_files)}")

    data_files = {p.name for p in (stage / "MaoLegacyZH").iterdir() if p.is_file()}
    if data_files != EXPECTED_DATA_FILES:
        raise RuntimeError(f"unexpected MaoLegacyZH files: {sorted(data_files)}")

    for path in stage.rglob("*"):
        if not path.is_file():
            continue
        rel = path.relative_to(stage).as_posix()
        if path.name.startswith("Unity") or path.suffix.lower() in {".assets", ".ress", ".resource", ".pdb"}:
            raise RuntimeError(f"forbidden file in scanner stage: {rel}")

    ps1 = stage / "_MaoLegacyZhScanner" / "scan.ps1"
    ps1_raw = ps1.read_bytes()
    if not ps1_raw.startswith(b"\xef\xbb\xbf") or b"\r\n" not in ps1_raw:
        raise RuntimeError("scan.ps1 must be UTF-8 with BOM and CRLF")

    cmd = stage / "检测漏译.cmd"
    cmd_raw = cmd.read_bytes()
    if cmd_raw.startswith(b"\xef\xbb\xbf") or b"\r\n" not in cmd_raw:
        raise RuntimeError("检测漏译.cmd must be UTF-8 without BOM and CRLF")

    for path in stage.rglob("*"):
        if not path.is_file() or path.suffix.lower() in {".exe", ".dll"}:
            continue
        text = path.read_text(encoding="utf-8", errors="ignore")
        match = PRIVATE_PATH_RE.search(text)
        if match:
            raise RuntimeError(
                f"privacy scan failed: found {match.group(0)!r} in {path.relative_to(stage).as_posix()}"
            )


def make_zip(stage: Path, archive_name: str) -> Path:
    archive = DIST / archive_name
    if archive.exists():
        archive.unlink()
    with zipfile.ZipFile(archive, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as handle:
        for path in sorted(item for item in stage.rglob("*") if item.is_file()):
            handle.write(path, path.relative_to(stage).as_posix())
    return archive


def main() -> int:
    parser = argparse.ArgumentParser(description="Build and verify the portable Windows untranslated-text scanner ZIP.")
    parser.add_argument("--version", default="scanner-v1")
    parser.add_argument("--skip-build", action="store_true")
    args = parser.parse_args()

    data_source = DEFAULT_DATA_DIR if args.skip_build else build_components()
    required = [
        BUILD_SCANNER_DIR / "MaoLegacyZh.Scanner.exe",
        BUILD_SCANNER_DIR / "Mono.Cecil.dll",
        data_source / "strings.map",
        data_source / "fragments.map",
        data_source / "textassets.map",
    ]
    missing = [str(p) for p in required if not p.is_file()]
    if missing:
        raise FileNotFoundError("missing scanner build inputs:\n" + "\n".join(missing))

    stage = DIST / "MaoLegacyZH-Scanner"
    reset_stage(stage)
    copy_scanner_files(stage, data_source)
    write_manifest(stage, args.version)
    verify_stage(stage)
    archive = make_zip(stage, "MaoLegacyZH-Scanner.zip")

    file_count = sum(1 for item in stage.rglob("*") if item.is_file())
    print(
        json.dumps(
            {
                "version": args.version,
                "stage": str(stage),
                "file_count": file_count,
                "archive": str(archive),
                "archive_size": archive.stat().st_size,
                "archive_sha256": sha256(archive),
            },
            ensure_ascii=False,
            indent=2,
        )
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
