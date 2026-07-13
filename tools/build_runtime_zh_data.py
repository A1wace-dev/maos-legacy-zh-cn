from __future__ import annotations

import argparse
import base64
import csv
import json
import re
import shutil
from collections import Counter, defaultdict
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
HAN_RE = re.compile(r"[\u3400-\u9fff]")
FORMAT_RE = re.compile(r"\{(\d+)\}")
PLACEHOLDER_RE = re.compile(r"\{[^{}]+\}|%[0-9$+\-.]*[a-zA-Z]")
RICH_TEXT_RE = re.compile(r"</?[a-zA-Z][^>]*>")
RUNTIME_UI_OVERRIDES = {
    "Play": "开始",
    "Quit": "退出",
    "Fastest": "最快",
    "Fast": "快速",
    "Simple": "简单",
    "Good": "良好",
    "Beautiful": "精美",
    "Fantastic": "极致",
}
RUNTIME_UI_FRAGMENT_OVERRIDES = {
    "Losses from corruption": "腐败损失",
    "Standard of living": "生活水平",
    "MAXIMUM INVESTMENT:": "最大投资：",
    "Maximum investment:\n": "最大投资：\n",
}
NON_DISPLAY_FRAGMENT_RE = re.compile(
    r"(?:^|_)(?:Part|Traits|Doctr|Country|Party|polit|new|old|StartModiefs)|_en\b|_ru\b"
)


def encode(value: str) -> str:
    return base64.b64encode(value.encode("utf-8")).decode("ascii")


def decode(value: str) -> str:
    return base64.b64decode(value).decode("utf-8")


def read_json(path: Path):
    return json.loads(path.read_text(encoding="utf-8"))


def is_english_slot(name: str) -> bool:
    return "_en" in name.lower()


def validate_textasset(source: str, target: str, name: str) -> list[str]:
    issues: list[str] = []
    source_lines = source.splitlines()
    target_lines = target.splitlines()
    if len(source_lines) != len(target_lines):
        issues.append(f"{name}: line count {len(source_lines)} -> {len(target_lines)}")
        return issues

    for line_number, target_line in enumerate(target_lines, 1):
        source_indexes = set(FORMAT_RE.findall(source_lines[line_number - 1]))
        target_indexes = set(FORMAT_RE.findall(target_line))
        unexpected_indexes = sorted(target_indexes - source_indexes)
        if unexpected_indexes:
            issues.append(
                f"{name}:{line_number}: translation introduced placeholders "
                f"{unexpected_indexes} not present in the English source"
            )
        if target_line.count("<color=") != target_line.count("</color>"):
            issues.append(f"{name}:{line_number}: unbalanced color tags")
    return issues


def is_safe_display_fragment(source: str) -> bool:
    stripped = source.strip()
    if len(stripped) < 4 or RICH_TEXT_RE.fullmatch(stripped):
        return False
    if stripped in {
        "Data", "Text", "name", "desc", "icon", "title", "language",
        "data14", "save_diff", "titleresult", "newway", "endway", "COUNT",
    }:
        return False
    if stripped.startswith("_") or NON_DISPLAY_FRAGMENT_RE.search(stripped):
        return False
    return True


def build(game_dir: Path) -> dict:
    game_dir = game_dir.resolve()
    if not (game_dir / "China.exe").is_file():
        raise FileNotFoundError(f"not a Mao's Legacy game directory: {game_dir}")

    source_dir = ROOT / "translation" / "textassets"
    translated_dir = ROOT / "translation" / "textassets_zh"
    manifest_path = source_dir / "manifest.json"
    scene_map_path = ROOT / "translation" / "scene_global_zh.json"
    output_dir = game_dir / "MaoLegacyZH"
    textasset_output = output_dir / "TextAssets"
    output_dir.mkdir(exist_ok=True)
    if textasset_output.exists():
        shutil.rmtree(textasset_output)
    textasset_output.mkdir(exist_ok=True)

    manifest = read_json(manifest_path)
    textasset_rows: list[tuple[str, str]] = []
    validation_issues: list[str] = []
    selected_names: list[str] = []

    for entry in manifest:
        name = entry["name"]
        if not is_english_slot(name):
            continue

        source_path = source_dir / entry["file"]
        target_path = translated_dir / entry["file"]
        if not source_path.is_file() or not target_path.is_file():
            validation_issues.append(f"{name}: source or translation file is missing")
            continue

        source = source_path.read_text(encoding="utf-8")
        target = target_path.read_text(encoding="utf-8")
        if not HAN_RE.search(target):
            validation_issues.append(f"{name}: translation contains no Chinese text")
            continue

        validation_issues.extend(validate_textasset(source, target, name))
        destination_name = f"{entry['path_id']}_{name}.txt"
        shutil.copyfile(target_path, textasset_output / destination_name)
        textasset_rows.append((name, f"TextAssets/{destination_name}"))
        selected_names.append(name)

    if validation_issues:
        raise ValueError("\n".join(validation_issues[:100]))

    scene_map = read_json(scene_map_path)
    display_map = {
        source: target
        for source, target in scene_map.items()
        if (
            source
            and target
            and source != target
            and HAN_RE.search(target)
            and not re.search(r"[\u0400-\u052f]", source)
        )
    }
    for source, target in list(display_map.items()):
        if "|" in source:
            display_map.setdefault(source.replace("|", "\n"), target.replace("|", "\n"))
    fragment_sources = set(display_map)
    line_variants = 0
    translation_conflicts = 0
    managed_translation_conflicts = 0

    def add_display(source: str, target: str) -> None:
        nonlocal translation_conflicts
        if not source or not target or source == target or not HAN_RE.search(target):
            return
        existing = display_map.get(source)
        if existing is not None and existing != target:
            translation_conflicts += 1
            return
        display_map[source] = target

    for source, target in RUNTIME_UI_OVERRIDES.items():
        add_display(source, target)
    for source, target in RUNTIME_UI_FRAGMENT_OVERRIDES.items():
        add_display(source, target)
        fragment_sources.add(source)

    for entry in manifest:
        if not is_english_slot(entry["name"]):
            continue
        source_path = source_dir / entry["file"]
        target_path = translated_dir / entry["file"]
        source_lines = source_path.read_text(encoding="utf-8").splitlines()
        target_lines = target_path.read_text(encoding="utf-8").splitlines()
        for source_line, target_line in zip(source_lines, target_lines):
            before = len(display_map)
            add_display(source_line, target_line)
            add_display(source_line.replace("|", "\n"), target_line.replace("|", "\n"))
            add_display(source_line.replace("{0}", "\n"), target_line.replace("{0}", "\n"))
            add_display(
                source_line.replace("|", "\n").replace("{0}", "\n"),
                target_line.replace("|", "\n").replace("{0}", "\n"),
            )
            source_segments = source_line.split("|")
            target_segments = target_line.split("|")
            if len(source_segments) == len(target_segments):
                for source_segment, target_segment in zip(source_segments, target_segments):
                    add_display(source_segment, target_segment)
            line_variants += len(display_map) - before

    managed_catalog_path = ROOT / "translation" / "managed" / "managed_strings_en_zh.tsv"
    managed_export_path = ROOT / "translation" / "managed" / "managed_strings_en.tsv"
    managed_total = 0
    managed_translated = 0
    managed_fragment_sources: set[str] = set()
    managed_validation_issues: list[str] = []
    if not managed_catalog_path.is_file():
        raise FileNotFoundError(f"managed translation catalog is missing: {managed_catalog_path}")
    if not managed_export_path.is_file():
        raise FileNotFoundError(f"managed string export is missing: {managed_export_path}")

    with managed_export_path.open("r", encoding="utf-8", newline="") as handle:
        composition_ids = {
            row["id"]
            for row in csv.DictReader(handle, delimiter="\t")
            if int(row.get("composition_occurrences") or 0) > 0
        }

    with managed_catalog_path.open("r", encoding="utf-8", newline="") as handle:
        for row in csv.DictReader(handle, delimiter="\t"):
            managed_total += 1
            source = decode(row["base64_source"])
            target_value = row.get("base64_target") or ""
            if not target_value:
                managed_validation_issues.append(f"{row['id']}: untranslated managed string")
                continue
            target = decode(target_value)
            managed_translated += 1
            if row["id"] in composition_ids and is_safe_display_fragment(source):
                managed_fragment_sources.add(source)
            if not HAN_RE.search(target):
                managed_validation_issues.append(f"{row['id']}: managed target contains no Chinese text")
            if re.search(r"[\u0400-\u052f]", target):
                managed_validation_issues.append(f"{row['id']}: managed target still contains Cyrillic")
            if Counter(PLACEHOLDER_RE.findall(source)) != Counter(PLACEHOLDER_RE.findall(target)):
                managed_validation_issues.append(f"{row['id']}: managed placeholder mismatch")
            if source.count("|") != target.count("|"):
                managed_validation_issues.append(f"{row['id']}: managed pipe count mismatch")
            if source.count("\n") != target.count("\n"):
                managed_validation_issues.append(f"{row['id']}: managed newline count mismatch")
            if Counter(RICH_TEXT_RE.findall(source)) != Counter(RICH_TEXT_RE.findall(target)):
                managed_validation_issues.append(f"{row['id']}: managed rich text mismatch")

            existing = display_map.get(source)
            if existing is not None and existing != target:
                managed_translation_conflicts += 1
                continue
            add_display(source, target)

    if managed_validation_issues:
        raise ValueError("\n".join(managed_validation_issues[:100]))

    display_rows = sorted(display_map.items(), key=lambda item: item[0])

    anchor_candidates: defaultdict[str, set[str]] = defaultdict(set)
    for source, _target in display_rows:
        if len(source) < 80 or not re.search(r"[A-Za-z]", source):
            continue
        starts = list(range(0, max(1, len(source) - 47), 48))
        final_start = max(0, len(source) - 48)
        if final_start not in starts:
            starts.append(final_start)
        for start in starts:
            anchor = source[start : start + 48]
            if len(anchor) == 48 and len(re.findall(r"[A-Za-z]", anchor)) >= 24:
                anchor_candidates[anchor].add(source)
    anchor_rows = sorted(
        (anchor, next(iter(sources)))
        for anchor, sources in anchor_candidates.items()
        if len(sources) == 1
    )

    with (output_dir / "strings.map").open("w", encoding="utf-8", newline="\n") as handle:
        handle.write("# base64(source)\\tbase64(target)\n")
        for source, target in display_rows:
            handle.write(f"{encode(source)}\t{encode(target)}\n")

    with (output_dir / "textassets.map").open("w", encoding="utf-8", newline="\n") as handle:
        handle.write("# base64(asset-name)\\trelative-file\n")
        for name, relative_path in sorted(textasset_rows):
            handle.write(f"{encode(name)}\t{relative_path}\n")

    with (output_dir / "fragments.map").open("w", encoding="utf-8", newline="\n") as handle:
        handle.write("# base64(source); sources allowed for in-string replacement\n")
        for source in sorted(fragment_sources | managed_fragment_sources):
            if source in display_map:
                handle.write(f"{encode(source)}\n")

    with (output_dir / "anchors.map").open("w", encoding="utf-8", newline="\n") as handle:
        handle.write("# base64(anchor)\\tbase64(full-source); unique long-text anchors\n")
        for anchor, source in anchor_rows:
            handle.write(f"{encode(anchor)}\t{encode(source)}\n")

    report = {
        "game_directory": "<game-root>",
        "language_base": "English",
        "textassets": len(textasset_rows),
        "textasset_names": sorted(selected_names),
        "display_strings": len(display_rows),
        "textasset_display_variants": line_variants,
        "translation_conflicts": translation_conflicts,
        "managed_translation_conflicts": managed_translation_conflicts,
        "managed_strings": managed_total,
        "managed_strings_translated": managed_translated,
        "managed_strings_pending": managed_total - managed_translated,
        "fragment_strings": len(fragment_sources),
        "managed_fragment_strings": len(managed_fragment_sources),
        "total_fragment_strings": len(fragment_sources | managed_fragment_sources),
        "long_text_anchors": len(anchor_rows),
        "english_assets_replaced": 0,
        "unity_asset_files_modified": 0,
    }
    (output_dir / "build-report.json").write_text(
        json.dumps(report, ensure_ascii=False, indent=2) + "\n",
        encoding="utf-8",
    )
    return report


def main() -> int:
    parser = argparse.ArgumentParser(
        description="Build external Mao's Legacy Chinese runtime data without editing Unity assets."
    )
    parser.add_argument(
        "game_dir",
        nargs="?",
        type=Path,
        default=ROOT / "Mao's Legacy ZH Clean",
    )
    args = parser.parse_args()
    report = build(args.game_dir)
    print(json.dumps(report, ensure_ascii=False, indent=2))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
