from __future__ import annotations

import argparse
import csv
import re
import sys
from pathlib import Path
from typing import Iterable


ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / ".local_py"))

import UnityPy  # noqa: E402


TEXT_TYPES = {"Text", "MonoBehaviour", "TextAsset"}
CONTROL_RE = re.compile(r"[\x00-\x08\x0b\x0c\x0e-\x1f]")


def has_letters(text: str) -> bool:
    return any(ch.isalpha() for ch in text)


def looks_like_text(text: str) -> bool:
    if len(text) < 2:
        return False
    if CONTROL_RE.search(text):
        return False
    if text.strip() != text:
        return False
    if not has_letters(text):
        return False
    # Skip long identifier-ish strings unless they contain spaces or markup.
    if len(text) > 80 and not any(ch in text for ch in " <>|.,;:!?-'"):
        return False
    return True


def read_u32(data: bytes, offset: int) -> int:
    return int.from_bytes(data[offset : offset + 4], "little", signed=False)


def iter_unity_strings(data: bytes) -> Iterable[tuple[int, int, str]]:
    offset = 0
    end = len(data)
    while offset + 4 <= end:
        length = read_u32(data, offset)
        if 0 < length <= 12000 and offset + 4 + length <= end:
            raw = data[offset + 4 : offset + 4 + length]
            padded_end = offset + 4 + ((length + 3) & ~3)
            if padded_end <= end and all(b == 0 for b in data[offset + 4 + length : padded_end]):
                try:
                    text = raw.decode("utf-8")
                except UnicodeDecodeError:
                    offset += 1
                    continue
                if looks_like_text(text):
                    yield offset, length, text
                    offset = max(offset + 4, padded_end)
                    continue
        offset += 1


def class_name(obj) -> str:
    try:
        return obj.type.name
    except Exception:  # noqa: BLE001
        return str(getattr(obj, "type_id", ""))


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("game_data", type=Path)
    parser.add_argument("--out", type=Path, default=ROOT / "translation" / "strings.csv")
    parser.add_argument("--all-types", action="store_true")
    args = parser.parse_args()

    files = [
        *sorted(args.game_data.glob("level*"), key=lambda p: (len(p.name), p.name)),
        *sorted(args.game_data.glob("sharedassets*.assets"), key=lambda p: (len(p.name), p.name)),
        args.game_data / "resources.assets",
        args.game_data / "globalgamemanagers.assets",
    ]
    args.out.parent.mkdir(parents=True, exist_ok=True)

    seen: set[tuple[str, str]] = set()
    rows: list[dict[str, str | int]] = []
    for file_path in files:
        if not file_path.is_file() or file_path.suffix == ".resS":
            continue
        try:
            env = UnityPy.load(str(file_path))
        except Exception as exc:  # noqa: BLE001
            print(f"skip {file_path}: {exc}", file=sys.stderr)
            continue
        for obj in env.objects:
            obj_type = class_name(obj)
            if not args.all_types and obj_type not in TEXT_TYPES:
                continue
            try:
                raw = obj.get_raw_data()
            except Exception:  # noqa: BLE001
                continue
            for offset, length, text in iter_unity_strings(raw):
                key = (obj_type, text)
                if key in seen:
                    continue
                seen.add(key)
                rows.append(
                    {
                        "file": str(file_path.relative_to(args.game_data.parent)),
                        "type": obj_type,
                        "path_id": obj.path_id,
                        "offset": offset,
                        "length": length,
                        "source": text,
                        "target": "",
                    }
                )

    with args.out.open("w", newline="", encoding="utf-8-sig") as handle:
        writer = csv.DictWriter(
            handle,
            fieldnames=["file", "type", "path_id", "offset", "length", "source", "target"],
        )
        writer.writeheader()
        writer.writerows(rows)

    print(f"wrote {len(rows)} rows to {args.out}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
