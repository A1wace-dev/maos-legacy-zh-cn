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
DEFAULT_VERSION = "1.8.5-zh-CN-v2"
DIST = ROOT / "dist"
BUILD_PATCHER_DIR = ROOT / "runtime_patch" / "build" / "patcher"
BUILD_RUNTIME_DIR = ROOT / "runtime_patch" / "build" / "runtime"
DEFAULT_DATA_DIR = DIST / "data" / "MaoLegacyZH"

PRIVATE_PATH_RE = re.compile(
    r"(?:C:\\Users\\|/home/antigravity|/Users/|[A-Za-z]:\\Games\\)",
    re.IGNORECASE,
)

EXPECTED_STAGE_TOP_FILES = {
    "manifest.json",
    "使用说明.txt",
    "卸载汉化.cmd",
    "安装汉化.cmd",
}

EXPECTED_SUPPORT_FILES = {
    "MaoLegacyZh.Patcher.exe",
    "MaoLegacyZh.Runtime.dll",
    "Mono.Cecil.dll",
    "Mono.Cecil.Rocks.dll",
    "install.ps1",
    "uninstall.ps1",
}


def sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for chunk in iter(lambda: handle.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest().upper()


def run_step(cmd: list[str], label: str) -> None:
    print(f"[build] {label}: {' '.join(cmd)}")
    completed = subprocess.run(cmd, cwd=ROOT)
    if completed.returncode != 0:
        raise RuntimeError(f"{label} failed with exit code {completed.returncode}")


def build_components(game_dir: Path | None) -> Path:
    patcher_csproj = ROOT / "runtime_patch" / "MaoLegacyZh.Patcher" / "MaoLegacyZh.Patcher.csproj"
    runtime_csproj = ROOT / "runtime_patch" / "MaoLegacyZh.Runtime" / "MaoLegacyZh.Runtime.csproj"

    run_step(
        ["dotnet", "build", str(patcher_csproj), "-c", "Release", "-o", str(BUILD_PATCHER_DIR)],
        "Build MaoLegacyZh.Patcher",
    )

    runtime_cmd = [
        "dotnet", "build", str(runtime_csproj), "-c", "Release", "-o", str(BUILD_RUNTIME_DIR)
    ]
    if game_dir is not None:
        managed = game_dir / "China_Data" / "Managed"
        if managed.is_dir():
            runtime_cmd.append(f"-p:GameManagedDir={managed}")
    run_step(runtime_cmd, "Build MaoLegacyZh.Runtime")

    run_step(
        [sys.executable, str(ROOT / "tools" / "audit_managed_translations.py"), "--english"],
        "Audit managed English translations",
    )
    run_step(
        [sys.executable, str(ROOT / "tools" / "audit_visible_english.py")],
        "Audit visible English translations",
    )

    data_out = DEFAULT_DATA_DIR
    run_step(
        [sys.executable, str(ROOT / "tools" / "build_runtime_zh_data.py"), "--out-dir", str(data_out)],
        "Build runtime Chinese data maps",
    )
    return data_out


def reset_stage(stage: Path) -> None:
    dist = DIST.resolve()
    resolved_stage = stage.resolve()
    if resolved_stage.parent != dist:
        raise RuntimeError(f"unsafe release path: {resolved_stage}")
    DIST.mkdir(parents=True, exist_ok=True)
    if stage.exists():
        shutil.rmtree(stage)
    stage.mkdir()


def copy_release_files(stage: Path, data_source: Path) -> None:
    data_target = stage / "MaoLegacyZH"
    data_target.mkdir()
    for name in (
        "anchors.map",
        "build-report.json",
        "fragments.map",
        "strings.map",
        "textassets.map",
    ):
        shutil.copy2(data_source / name, data_target / name)
    shutil.copytree(data_source / "TextAssets", data_target / "TextAssets")

    support = stage / "_MaoLegacyZhPatch"
    support.mkdir()
    shutil.copy2(BUILD_PATCHER_DIR / "MaoLegacyZh.Patcher.exe", support)
    shutil.copy2(BUILD_PATCHER_DIR / "Mono.Cecil.dll", support)
    shutil.copy2(BUILD_PATCHER_DIR / "Mono.Cecil.Rocks.dll", support)
    shutil.copy2(BUILD_RUNTIME_DIR / "MaoLegacyZh.Runtime.dll", support)
    shutil.copy2(ROOT / "release" / "install.ps1", support)
    shutil.copy2(ROOT / "release" / "uninstall.ps1", support)

    shutil.copy2(ROOT / "release" / "安装汉化.cmd", stage)
    shutil.copy2(ROOT / "release" / "卸载汉化.cmd", stage)
    shutil.copy2(ROOT / "release" / "使用说明.txt", stage)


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
        "patch_version": version,
        "game_version": "1.8.5",
        "language_base": "English",
        "contains_game_assets": False,
        "files": files,
    }
    (stage / "manifest.json").write_text(
        json.dumps(manifest, ensure_ascii=False, indent=2) + "\n",
        encoding="utf-8",
    )


def verify_stage(stage: Path) -> None:
    top_files = {p.name for p in stage.iterdir() if p.is_file()}
    if top_files != EXPECTED_STAGE_TOP_FILES:
        raise RuntimeError(f"unexpected top-level files: {sorted(top_files)}")

    support_files = {p.name for p in (stage / "_MaoLegacyZhPatch").iterdir() if p.is_file()}
    if support_files != EXPECTED_SUPPORT_FILES:
        raise RuntimeError(f"unexpected _MaoLegacyZhPatch files: {sorted(support_files)}")

    # Ensure no Unity stub DLLs or game assets slipped into the stage.
    for path in stage.rglob("*"):
        if not path.is_file():
            continue
        rel = path.relative_to(stage).as_posix()
        if path.name.startswith("Unity") or path.suffix.lower() in {".assets", ".ress", ".resource", ".pdb"}:
            raise RuntimeError(f"forbidden file in release stage: {rel}")

    # Verify Windows PowerShell scripts have UTF-8 BOM + CRLF, and .cmd files have CRLF without BOM.
    for ps1 in (stage / "_MaoLegacyZhPatch" / "install.ps1", stage / "_MaoLegacyZhPatch" / "uninstall.ps1"):
        raw = ps1.read_bytes()
        if not raw.startswith(b"\xef\xbb\xbf") or b"\r\n" not in raw:
            raise RuntimeError(f"{ps1.name} must be UTF-8 with BOM and CRLF")
    for cmd in (stage / "安装汉化.cmd", stage / "卸载汉化.cmd"):
        raw = cmd.read_bytes()
        if raw.startswith(b"\xef\xbb\xbf") or b"\r\n" not in raw:
            raise RuntimeError(f"{cmd.name} must be UTF-8 without BOM and CRLF")

    # Privacy scan across text/json/script files in stage.
    for path in stage.rglob("*"):
        if not path.is_file() or path.suffix.lower() in {".exe", ".dll"}:
            continue
        text = path.read_text(encoding="utf-8", errors="ignore")
        match = PRIVATE_PATH_RE.search(text)
        if match:
            raise RuntimeError(
                f"privacy scan failed: found {match.group(0)!r} in {path.relative_to(stage).as_posix()}"
            )


def make_zip(stage: Path, version: str) -> Path:
    archive = DIST / f"MaoLegacyZH-{version}.zip"
    if archive.exists():
        archive.unlink()
    with zipfile.ZipFile(archive, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as handle:
        for path in sorted(item for item in stage.rglob("*") if item.is_file()):
            handle.write(path, path.relative_to(stage).as_posix())
    return archive


def main() -> int:
    parser = argparse.ArgumentParser(description="Build and verify the Mao's Legacy Chinese release ZIP.")
    parser.add_argument("--version", default=DEFAULT_VERSION)
    parser.add_argument("--game-dir", type=Path, default=None)
    parser.add_argument("--skip-build", action="store_true")
    args = parser.parse_args()

    if args.skip_build:
        data_source = (
            args.game_dir / "MaoLegacyZH"
            if args.game_dir is not None and (args.game_dir / "MaoLegacyZH" / "strings.map").is_file()
            else DEFAULT_DATA_DIR
        )
    else:
        data_source = build_components(args.game_dir)

    required = [
        data_source / "strings.map",
        data_source / "fragments.map",
        data_source / "anchors.map",
        data_source / "textassets.map",
        BUILD_PATCHER_DIR / "MaoLegacyZh.Patcher.exe",
        BUILD_PATCHER_DIR / "Mono.Cecil.dll",
        BUILD_PATCHER_DIR / "Mono.Cecil.Rocks.dll",
        BUILD_RUNTIME_DIR / "MaoLegacyZh.Runtime.dll",
    ]
    missing = [str(path) for path in required if not path.is_file()]
    if missing:
        raise FileNotFoundError("missing release inputs:\n" + "\n".join(missing))

    stage = DIST / f"MaoLegacyZH-{args.version}"
    reset_stage(stage)
    copy_release_files(stage, data_source)
    write_manifest(stage, args.version)
    verify_stage(stage)
    archive = make_zip(stage, args.version)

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
