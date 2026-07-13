from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path
from typing import Any


ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / ".local_py"))

import UnityPy  # noqa: E402


def iter_strings(value: Any, prefix: str = ""):
    if isinstance(value, str):
        if value:
            yield prefix, value
        return
    if isinstance(value, dict):
        for key, item in value.items():
            child_prefix = f"{prefix}.{key}" if prefix else str(key)
            yield from iter_strings(item, child_prefix)
        return
    if isinstance(value, list):
        for index, item in enumerate(value):
            child_prefix = f"{prefix}[{index}]"
            yield from iter_strings(item, child_prefix)


def preview(text: str, limit: int = 140) -> str:
    text = text.replace("\r", "\\r").replace("\n", "\\n")
    if len(text) > limit:
        return text[: limit - 1] + "…"
    return text


def inspect_file(path: Path, min_length: int):
    env = UnityPy.load(str(path))
    rows = []
    for obj in env.objects:
        type_name = obj.type.name
        if type_name not in {"TextAsset", "MonoBehaviour"}:
            continue

        name = ""
        strings = []
        try:
            data = obj.read()
            name = getattr(data, "name", "") or getattr(data, "m_Name", "") or ""
            if type_name == "TextAsset":
                script = getattr(data, "script", "")
                if isinstance(script, bytes):
                    try:
                        script = script.decode("utf-8")
                    except UnicodeDecodeError:
                        script = script.decode("utf-8", errors="replace")
                if script:
                    strings.append(("script", script))
            else:
                tree = obj.read_typetree()
                if not name:
                    name = tree.get("m_Name", "")
                strings.extend(iter_strings(tree))
        except Exception as exc:  # noqa: BLE001
            rows.append(
                {
                    "file": str(path),
                    "path_id": obj.path_id,
                    "type": type_name,
                    "name": name,
                    "error": repr(exc),
                }
            )
            continue

        selected = [(field, text) for field, text in strings if len(text) >= min_length]
        if not selected:
            continue
        rows.append(
            {
                "file": str(path),
                "path_id": obj.path_id,
                "type": type_name,
                "name": name,
                "string_count": len(selected),
                "samples": [
                    {
                        "field": field,
                        "length": len(text),
                        "text": preview(text),
                    }
                    for field, text in selected[:6]
                ],
            }
        )
    return rows


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("paths", nargs="+", type=Path)
    parser.add_argument("--min-length", type=int, default=3)
    args = parser.parse_args()

    for path in args.paths:
        if path.is_dir():
            candidates = [
                *path.glob("level*"),
                *path.glob("sharedassets*.assets"),
                path / "resources.assets",
                path / "globalgamemanagers.assets",
            ]
        else:
            candidates = [path]
        for candidate in candidates:
            if not candidate.is_file() or candidate.suffix == ".resS":
                continue
            rows = inspect_file(candidate, args.min_length)
            if rows:
                print(json.dumps(rows, ensure_ascii=False, indent=2))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
