from __future__ import annotations

import argparse
import json
import re
import sys
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / ".local_py"))

import UnityPy  # noqa: E402


SAFE_NAME_RE = re.compile(r"[^A-Za-z0-9_.-]+")


def safe_name(name: str) -> str:
    name = SAFE_NAME_RE.sub("_", name).strip("_")
    return name or "unnamed"


def read_u32(data: bytes, offset: int) -> int:
    return int.from_bytes(data[offset : offset + 4], "little", signed=False)


def read_unity_string(data: bytes, offset: int) -> tuple[str, int]:
    length = read_u32(data, offset)
    start = offset + 4
    end = start + length
    text = data[start:end].decode("utf-8", errors="replace")
    padded_end = offset + 4 + ((length + 3) & ~3)
    return text, padded_end


def get_textasset_name_and_script(obj) -> tuple[str, str]:
    # UnityPy 1.25 decodes TextAsset.m_Script incorrectly for this Unity build,
    # so parse the standard serialized string layout directly.
    raw = obj.get_raw_data()
    name, offset = read_unity_string(raw, 0)
    script, _ = read_unity_string(raw, offset)
    return name, script


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("asset", type=Path)
    parser.add_argument("--out-dir", type=Path, default=ROOT / "translation" / "textassets")
    args = parser.parse_args()

    env = UnityPy.load(str(args.asset))
    args.out_dir.mkdir(parents=True, exist_ok=True)
    manifest = []

    for obj in env.objects:
        if obj.type.name != "TextAsset":
            continue
        name, text = get_textasset_name_and_script(obj)
        out_name = f"{obj.path_id}_{safe_name(name)}.txt"
        out_path = args.out_dir / out_name
        out_path.write_text(text, encoding="utf-8", newline="")
        manifest.append(
            {
                "asset": str(args.asset),
                "path_id": obj.path_id,
                "name": name,
                "file": out_name,
                "chars": len(text),
            }
        )

    manifest_path = args.out_dir / "manifest.json"
    manifest_path.write_text(json.dumps(manifest, ensure_ascii=False, indent=2), encoding="utf-8")
    print(f"exported {len(manifest)} TextAssets to {args.out_dir}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
