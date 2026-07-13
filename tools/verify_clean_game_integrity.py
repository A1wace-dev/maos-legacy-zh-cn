from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
DEFAULT_SOURCE = Path(r"C:\Program Files (x86)\Steam\steamapps\common\Mao's Legacy")
DEFAULT_COPY = ROOT / "Mao's Legacy ZH Clean"
ALLOWED_MODIFIED = {
    "China_Data/Managed/Assembly-CSharp.dll",
    "China_Data/Managed/Assembly-CSharp-firstpass.dll",
    "China_Data/Managed/NewResolutionDialog.dll",
}
ALLOWED_EXTRA = {
    "China_Data/Managed/Assembly-CSharp.dll.original",
    "China_Data/Managed/Assembly-CSharp-firstpass.dll.original",
    "China_Data/Managed/NewResolutionDialog.dll.original",
    "China_Data/Managed/MaoLegacyZh.Runtime.dll",
}


def normalized(path: Path, root: Path) -> str:
    return path.relative_to(root).as_posix()


def sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for chunk in iter(lambda: handle.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest().upper()


def files(root: Path) -> dict[str, Path]:
    return {
        normalized(path, root): path
        for path in root.rglob("*")
        if path.is_file()
    }


def is_runtime_mutable(relative_path: str) -> bool:
    path = Path(relative_path)
    return (
        path.parent.as_posix() == "NewData"
        and (path.suffix in {".save", ".smeta"} or path.name == "saves.json")
    )


def verify(source: Path, copy: Path) -> dict[str, object]:
    source = source.resolve()
    copy = copy.resolve()
    if not (source / "China.exe").is_file():
        raise FileNotFoundError(f"Steam source game is missing: {source}")
    if not (copy / "China.exe").is_file():
        raise FileNotFoundError(f"working game copy is missing: {copy}")

    source_files = files(source)
    copy_files = files(copy)
    missing = sorted(
        path for path in set(source_files) - set(copy_files) if not is_runtime_mutable(path)
    )
    extra = sorted(set(copy_files) - set(source_files))
    unexpected_extra = [
        path
        for path in extra
        if path not in ALLOWED_EXTRA
        and not path.startswith("MaoLegacyZH/")
        and not is_runtime_mutable(path)
    ]
    mismatches: list[dict[str, object]] = []
    allowed_modified: list[dict[str, str]] = []
    runtime_mutable: list[str] = sorted(
        path for path in copy_files if is_runtime_mutable(path)
    )
    checked_equal = 0

    for relative_path in sorted(set(source_files) & set(copy_files)):
        source_path = source_files[relative_path]
        copy_path = copy_files[relative_path]
        if source_path.stat().st_size == copy_path.stat().st_size:
            source_hash = sha256(source_path)
            copy_hash = sha256(copy_path)
        else:
            source_hash = sha256(source_path)
            copy_hash = sha256(copy_path)

        if source_hash == copy_hash:
            checked_equal += 1
            continue
        item = {
            "path": relative_path,
            "source_sha256": source_hash,
            "copy_sha256": copy_hash,
        }
        if is_runtime_mutable(relative_path):
            continue
        if relative_path in ALLOWED_MODIFIED:
            allowed_modified.append(item)
        else:
            mismatches.append(item)

    unity_asset_mismatches = [
        item
        for item in mismatches
        if item["path"].startswith("China_Data/")
        and (
            Path(item["path"]).name.startswith("level")
            or Path(item["path"]).name.startswith("sharedassets")
            or Path(item["path"]).name == "resources.assets"
            or Path(item["path"]).suffix in {".assets", ".resS", ".resource"}
        )
    ]
    report = {
        "steam_source": str(source),
        "working_copy": str(copy),
        "source_files": len(source_files),
        "copy_files": len(copy_files),
        "equal_original_files": checked_equal,
        "allowed_modified": allowed_modified,
        "runtime_mutable": runtime_mutable,
        "missing": missing,
        "unexpected_extra": unexpected_extra,
        "unexpected_mismatches": mismatches,
        "unity_asset_mismatches": unity_asset_mismatches,
        "passed": not missing and not unexpected_extra and not mismatches,
    }
    report_path = copy / "MaoLegacyZH" / "integrity-report.json"
    report_path.parent.mkdir(exist_ok=True)
    report_path.write_text(
        json.dumps(report, ensure_ascii=False, indent=2) + "\n",
        encoding="utf-8",
    )
    return report


def main() -> int:
    parser = argparse.ArgumentParser(description="Verify that the Chinese work copy preserves original Unity assets.")
    parser.add_argument("--source", type=Path, default=DEFAULT_SOURCE)
    parser.add_argument("--copy", type=Path, default=DEFAULT_COPY)
    args = parser.parse_args()
    report = verify(args.source, args.copy)
    print(json.dumps(report, ensure_ascii=False, indent=2))
    return 0 if report["passed"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
