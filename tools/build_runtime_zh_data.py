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
CYRILLIC_RE = re.compile(r"[\u0400-\u052f]")
FORMAT_RE = re.compile(r"\{(\d+)\}")
PLACEHOLDER_RE = re.compile(r"\{[^{}]+\}|%[0-9$+\-.]*[a-zA-Z]")
RICH_TEXT_RE = re.compile(r"</?[a-zA-Z][^>]*>")
WHITESPACE_RE = re.compile(r"\s+")
ASCII_WORD_RE = re.compile(r"[A-Za-z]{2,}")

RUNTIME_UI_OVERRIDES = {
    "Play": "开始",
    "Quit": "退出",
    "Fastest": "最快",
    "Fast": "快速",
    "Simple": "简单",
    "Good": "良好",
    "Beautiful": "精美",
    "Fantastic": "极致",
    "English": "简体中文（英文槽）",
    "Screen Resolution": "屏幕分辨率",
    "Graphics Quality": "画质等级",
    "Windowed": "窗口模式",
    "Fullscreen": "全屏模式",
    "Display": "显示器",
}

RUNTIME_UI_FRAGMENT_OVERRIDES = {
    "Losses from corruption": "腐败损失",
    "Standard of living": "生活水平",
    "MAXIMUM INVESTMENT:": "最大投资：",
    "Maximum investment:\n": "最大投资：\n",
    "from the budget": "来自预算",
    "from budget": "来自预算",
    "Parties (": "政党 (",
}

# Internal identifiers, parser tokens, asset paths, or debug log strings that
# must never be exposed in runtime display translation maps.
NON_DISPLAY_EXACT = {
    "Data", "Text", "name", "desc", "icon", "title", "language",
    "data14", "save_diff", "titleresult", "newway", "endway", "COUNT",
    "newevent", "endevent", "option", "result", "locked",
    "Fonts/Capture_it",
    "Slot {0}: face_type={1}, face_parts=[{2}], jacket={3}",
    "After rendering Slot {0}: face_type={1}, face_parts=[{2}], jacket={3}",
}

NON_DISPLAY_PATTERN_RE = re.compile(
    r"^(?:gamerules\d+|Fonts/|Sprites/|Textures/|Audio/|Prefabs/)"
    r"|(?:^|_)(?:Part|Traits|Doctr|Country|Party|polit|new|old|StartModiefs)(?:_|\d|$)"
    r"|_en\b|_ru\b"
)


def encode(value: str) -> str:
    return base64.b64encode(value.encode("utf-8")).decode("ascii")


def decode(value: str) -> str:
    return base64.b64decode(value).decode("utf-8")


def read_json(path: Path):
    return json.loads(path.read_text(encoding="utf-8"))


def is_english_slot(name: str) -> bool:
    return "_en" in name.lower()


def is_non_display_key(source: str) -> bool:
    stripped = source.strip()
    if not stripped or stripped in NON_DISPLAY_EXACT or source in NON_DISPLAY_EXACT:
        return True
    if RICH_TEXT_RE.fullmatch(stripped):
        return True
    if NON_DISPLAY_PATTERN_RE.search(stripped):
        return True
    return False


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
    """Only allow safe multi-word phrases, explicit label prefixes, or rich-text
    phrases for in-string replacement. Single short words (e.g. 'Date', 'Firm',
    'Close', 'Army', 'Gang') must only match via exact or structural lookup so
    they never corrupt unrelated English words or Unity rich-text tags.
    """
    if is_non_display_key(source):
        return False
    stripped = source.strip()
    if len(stripped) < 5:
        return False
    if stripped.startswith("_"):
        return False
    # Never allow fragments containing raw format placeholders as substring replacements.
    if PLACEHOLDER_RE.search(stripped):
        return False
    # Rich-text wrapped labels like '<color=green>Reformer</color>' are unambiguous.
    if stripped.startswith("<") and stripped.endswith(">") and RICH_TEXT_RE.search(stripped):
        return True
    # Explicit label prefixes ending with ':' or ' -' (e.g. 'Industry: ', 'Difficulty: ')
    if stripped.endswith(":") or source.endswith(": ") or source.endswith(":\n"):
        return len(stripped) >= 5
    # Multi-word phrases (at least 2 Latin words and >= 8 chars) are safe with word boundaries.
    words = ASCII_WORD_RE.findall(RICH_TEXT_RE.sub(" ", stripped))
    if len(words) >= 2 and len(stripped) >= 8:
        return True
    return False


def normalize_for_anchor(text: str) -> str:
    plain = RICH_TEXT_RE.sub("", text)
    plain = plain.replace("\r", "").replace("\n", " ").replace("|", " ")
    plain = WHITESPACE_RE.sub(" ", plain).strip()
    # Keep printable ASCII only for deterministic anchor indexing.
    return "".join(ch if 32 <= ord(ch) < 127 else " " for ch in plain)


def pick_anchor_windows(normalized: str, window: int = 36, max_anchors: int = 4) -> list[str]:
    if len(normalized) < 80:
        return []
    max_start = len(normalized) - window
    if max_start <= 0:
        return []
    fractions = (0.12, 0.36, 0.62, 0.84)
    anchors: list[str] = []
    seen: set[str] = set()
    for frac in fractions[:max_anchors]:
        start = int(max_start * frac)
        # Snap forward to a word boundary when possible.
        space_pos = normalized.find(" ", start, min(len(normalized), start + 16))
        if space_pos != -1 and space_pos + 1 <= max_start:
            start = space_pos + 1
        candidate = normalized[start : start + window]
        if (
            len(candidate) == window
            and candidate not in seen
            and len(re.findall(r"[A-Za-z]", candidate)) >= 20
        ):
            seen.add(candidate)
            anchors.append(candidate)
    return anchors


def resolve_output_dir(target_dir: Path | None, out_dir: Path | None) -> tuple[Path, str]:
    if out_dir is not None:
        return out_dir.resolve(), "<standalone-output>"
    if target_dir is not None:
        resolved = target_dir.resolve()
        if (resolved / "China.exe").is_file():
            return resolved / "MaoLegacyZH", "<game-root>"
        # Allow targeting an arbitrary output directory without requiring China.exe.
        return (resolved / "MaoLegacyZH" if resolved.name != "MaoLegacyZH" else resolved), "<custom-output>"
    return (ROOT / "dist" / "data" / "MaoLegacyZH").resolve(), "<repo-dist>"


def build(game_dir: Path | None = None, out_dir: Path | None = None) -> dict:
    output_dir, label = resolve_output_dir(game_dir, out_dir)
    source_dir = ROOT / "translation" / "textassets"
    translated_dir = ROOT / "translation" / "textassets_zh"
    manifest_path = source_dir / "manifest.json"
    scene_map_path = ROOT / "translation" / "scene_global_zh.json"
    textasset_output = output_dir / "TextAssets"

    output_dir.mkdir(parents=True, exist_ok=True)
    if textasset_output.exists():
        shutil.rmtree(textasset_output)
    textasset_output.mkdir(parents=True, exist_ok=True)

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
    display_map: dict[str, str] = {}
    fragment_sources: set[str] = set()
    line_variants = 0
    translation_conflicts = 0
    managed_translation_conflicts = 0
    filtered_non_display = 0

    def add_display(source: str, target: str, *, allow_override: bool = False) -> bool:
        nonlocal translation_conflicts, filtered_non_display
        if not source or not target or source == target or not HAN_RE.search(target):
            return False
        if CYRILLIC_RE.search(source):
            return False
        if is_non_display_key(source):
            filtered_non_display += 1
            return False
        existing = display_map.get(source)
        if existing is not None and existing != target:
            if allow_override:
                display_map[source] = target
                return True
            translation_conflicts += 1
            return False
        display_map[source] = target
        return True

    # 1. Manual runtime UI overrides have highest priority.
    for source, target in RUNTIME_UI_OVERRIDES.items():
        add_display(source, target, allow_override=True)
    for source, target in RUNTIME_UI_FRAGMENT_OVERRIDES.items():
        if add_display(source, target, allow_override=True) and len(source) >= 5:
            fragment_sources.add(source)

    # 2. Scene global UI translations.
    for source, target in scene_map.items():
        if add_display(source, target):
            if is_safe_display_fragment(source):
                fragment_sources.add(source)
            if "|" in source:
                nl_src = source.replace("|", "\n")
                nl_tgt = target.replace("|", "\n")
                if add_display(nl_src, nl_tgt) and is_safe_display_fragment(nl_src):
                    fragment_sources.add(nl_src)

    # 3. English TextAsset lines & pipe/newline variants.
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

    # 4. Managed assembly English string translations.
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
            if not HAN_RE.search(target):
                managed_validation_issues.append(f"{row['id']}: managed target contains no Chinese text")
            if CYRILLIC_RE.search(target):
                managed_validation_issues.append(f"{row['id']}: managed target still contains Cyrillic")
            if Counter(PLACEHOLDER_RE.findall(source)) != Counter(PLACEHOLDER_RE.findall(target)):
                managed_validation_issues.append(f"{row['id']}: managed placeholder mismatch")
            if source.count("|") != target.count("|"):
                managed_validation_issues.append(f"{row['id']}: managed pipe count mismatch")
            if source.count("\n") != target.count("\n"):
                managed_validation_issues.append(f"{row['id']}: managed newline count mismatch")
            if Counter(RICH_TEXT_RE.findall(source)) != Counter(RICH_TEXT_RE.findall(target)):
                managed_validation_issues.append(f"{row['id']}: managed rich text mismatch")

            if is_non_display_key(source):
                filtered_non_display += 1
                continue

            if row["id"] in composition_ids and is_safe_display_fragment(source):
                managed_fragment_sources.add(source)

            existing = display_map.get(source)
            if existing is not None and existing != target:
                managed_translation_conflicts += 1
                continue
            add_display(source, target)

    if managed_validation_issues:
        raise ValueError("\n".join(managed_validation_issues[:100]))

    display_rows = sorted(display_map.items(), key=lambda item: item[0])

    # 5. Build compact indexed anchors (referencing 0-based index into strings.map).
    # Only emit up to 4 normalized 36-char anchors per unique long source to keep
    # anchors.map tiny (~200 KB instead of 41 MB) and enable O(1) indexed lookup.
    anchor_candidates: defaultdict[str, set[int]] = defaultdict(set)
    seen_normalized_sources: set[str] = set()
    for index, (source, _target) in enumerate(display_rows):
        if len(source) < 80 or not re.search(r"[A-Za-z]", source):
            continue
        norm = normalize_for_anchor(source)
        if len(norm) < 80 or norm in seen_normalized_sources:
            continue
        seen_normalized_sources.add(norm)
        for anchor in pick_anchor_windows(norm, window=36, max_anchors=4):
            anchor_candidates[anchor].add(index)

    anchor_rows = sorted(
        (anchor, next(iter(indices)))
        for anchor, indices in anchor_candidates.items()
        if len(indices) == 1
    )

    with (output_dir / "strings.map").open("w", encoding="utf-8", newline="\n") as handle:
        handle.write("# base64(source)\\tbase64(target)\n")
        for source, target in display_rows:
            handle.write(f"{encode(source)}\t{encode(target)}\n")

    with (output_dir / "textassets.map").open("w", encoding="utf-8", newline="\n") as handle:
        handle.write("# base64(asset-name)\\trelative-file\n")
        for name, relative_path in sorted(textasset_rows):
            handle.write(f"{encode(name)}\t{relative_path}\n")

    safe_fragments = sorted(
        source
        for source in (fragment_sources | managed_fragment_sources)
        if source in display_map
        and (source in RUNTIME_UI_FRAGMENT_OVERRIDES or is_safe_display_fragment(source))
    )
    with (output_dir / "fragments.map").open("w", encoding="utf-8", newline="\n") as handle:
        handle.write("# base64(source); safe phrases allowed for in-string replacement\n")
        for source in safe_fragments:
            handle.write(f"{encode(source)}\n")

    with (output_dir / "anchors.map").open("w", encoding="utf-8", newline="\n") as handle:
        handle.write("# v2 base64(normalized-anchor)\\tstring-index\n")
        for anchor, index in anchor_rows:
            handle.write(f"{encode(anchor)}\t{index}\n")

    report = {
        "game_directory": label,
        "language_base": "English",
        "anchor_format_version": 2,
        "textassets": len(textasset_rows),
        "textasset_names": sorted(selected_names),
        "display_strings": len(display_rows),
        "textasset_display_variants": line_variants,
        "filtered_non_display_keys": filtered_non_display,
        "translation_conflicts": translation_conflicts,
        "managed_translation_conflicts": managed_translation_conflicts,
        "managed_strings": managed_total,
        "managed_strings_translated": managed_translated,
        "managed_strings_pending": managed_total - managed_translated,
        "fragment_strings": len(fragment_sources),
        "managed_fragment_strings": len(managed_fragment_sources),
        "total_fragment_strings": len(safe_fragments),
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
        default=None,
        help="Optional game root directory (writes to <game_dir>/MaoLegacyZH).",
    )
    parser.add_argument(
        "--out-dir",
        type=Path,
        default=None,
        help="Optional explicit output directory for MaoLegacyZH data files.",
    )
    args = parser.parse_args()
    report = build(args.game_dir, args.out_dir)
    print(json.dumps(report, ensure_ascii=False, indent=2))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
