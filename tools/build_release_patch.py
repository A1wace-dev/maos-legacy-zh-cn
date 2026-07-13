from __future__ import annotations

import hashlib
import json
import shutil
import zipfile
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
VERSION = "1.8.5-zh-CN-preview"
DIST = ROOT / "dist"
STAGE = DIST / f"MaoLegacyZH-{VERSION}"
GAME = ROOT / "Mao's Legacy ZH Clean"


def sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for chunk in iter(lambda: handle.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest().upper()


def reset_stage() -> None:
    dist = DIST.resolve()
    stage = STAGE.resolve()
    if stage.parent != dist:
        raise RuntimeError(f"unsafe release path: {stage}")
    DIST.mkdir(exist_ok=True)
    if STAGE.exists():
        shutil.rmtree(STAGE)
    STAGE.mkdir()


def copy_release_files() -> None:
    data_source = GAME / "MaoLegacyZH"
    data_target = STAGE / "MaoLegacyZH"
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

    support = STAGE / "_MaoLegacyZhPatch"
    support.mkdir()
    shutil.copy2(ROOT / "runtime_patch" / "build" / "patcher" / "MaoLegacyZh.Patcher.exe", support)
    shutil.copy2(ROOT / "runtime_patch" / "build" / "patcher" / "Mono.Cecil.dll", support)
    shutil.copy2(ROOT / "runtime_patch" / "build" / "runtime" / "MaoLegacyZh.Runtime.dll", support)
    shutil.copy2(ROOT / "release" / "install.ps1", support)
    shutil.copy2(ROOT / "release" / "uninstall.ps1", support)
    shutil.copy2(ROOT / "release" / "安装汉化.cmd", STAGE)
    shutil.copy2(ROOT / "release" / "卸载汉化.cmd", STAGE)
    shutil.copy2(ROOT / "release" / "使用说明.txt", STAGE)


def write_manifest() -> None:
    files = []
    for path in sorted(item for item in STAGE.rglob("*") if item.is_file()):
        files.append(
            {
                "path": path.relative_to(STAGE).as_posix(),
                "size": path.stat().st_size,
                "sha256": sha256(path),
            }
        )
    manifest = {
        "patch_version": VERSION,
        "game_version": "1.8.5",
        "language_base": "English",
        "contains_game_assets": False,
        "files": files,
    }
    (STAGE / "manifest.json").write_text(
        json.dumps(manifest, ensure_ascii=False, indent=2) + "\n",
        encoding="utf-8",
    )


def make_zip() -> Path:
    archive = DIST / f"MaoLegacyZH-{VERSION}.zip"
    if archive.exists():
        archive.unlink()
    with zipfile.ZipFile(archive, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as handle:
        for path in sorted(item for item in STAGE.rglob("*") if item.is_file()):
            handle.write(path, path.relative_to(STAGE))
    return archive


def main() -> int:
    required = [
        GAME / "MaoLegacyZH" / "strings.map",
        ROOT / "runtime_patch" / "build" / "patcher" / "MaoLegacyZh.Patcher.exe",
        ROOT / "runtime_patch" / "build" / "patcher" / "Mono.Cecil.dll",
        ROOT / "runtime_patch" / "build" / "runtime" / "MaoLegacyZh.Runtime.dll",
    ]
    missing = [str(path) for path in required if not path.is_file()]
    if missing:
        raise FileNotFoundError("missing release inputs:\n" + "\n".join(missing))

    reset_stage()
    copy_release_files()
    write_manifest()
    archive = make_zip()
    print(
        json.dumps(
            {
                "stage": str(STAGE),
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
