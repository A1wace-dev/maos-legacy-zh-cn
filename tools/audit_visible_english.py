from __future__ import annotations

import argparse
import json
import re
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
HAN_RE = re.compile(r"[\u3400-\u9fff]")
CYRILLIC_RE = re.compile(r"[\u0400-\u052f]")
LATIN_WORD_RE = re.compile(r"[A-Za-z][A-Za-z'-]{2,}")
RICH_TEXT_RE = re.compile(r"</?[A-Za-z][^>]*>")
PLACEHOLDER_RE = re.compile(r"\{[^{}]+\}|%[0-9$+\-.]*[A-Za-z]")
ALLOWED_WORDS = {
    "AI", "CCP", "CMC", "CMEA", "CPC", "CYLK", "GDP", "KGB", "MFA",
    "NATO", "OGAS", "PLA", "PRC", "UN", "USA", "USSR", "UTC",
}


def visible_latin_words(value: str) -> list[str]:
    plain = PLACEHOLDER_RE.sub("", RICH_TEXT_RE.sub("", value))
    return [
        word
        for word in LATIN_WORD_RE.findall(plain)
        if word.upper() not in ALLOWED_WORDS
        and not (word.isupper() and len(word) <= 24)
    ]


def suspicious_english(value: str) -> tuple[bool, list[str]]:
    words = visible_latin_words(value)
    latin_letters = sum(len(re.findall(r"[A-Za-z]", word)) for word in words)
    han = len(HAN_RE.findall(value))
    suspicious = len(words) >= 2 or latin_letters > max(18, han * 0.45)
    return suspicious, words


def audit_pair(source: str, target: str, location: str, hard: list[dict], suspicious: list[dict]) -> None:
    if CYRILLIC_RE.search(target):
        hard.append({"location": location, "reason": "cyrillic_remaining", "target": target})
    if source != target and re.search(r"[A-Za-z]", source) and not HAN_RE.search(target):
        hard.append({"location": location, "reason": "no_chinese", "source": source, "target": target})
    flagged, words = suspicious_english(target)
    if flagged:
        suspicious.append(
            {
                "location": location,
                "reason": "visible_english_remaining",
                "words": words,
                "source": source,
                "target": target,
            }
        )


def main() -> int:
    parser = argparse.ArgumentParser(description="Audit English-source visible Chinese localization data.")
    parser.add_argument(
        "--report",
        type=Path,
        default=ROOT / "translation" / "visible-english-audit.json",
    )
    args = parser.parse_args()

    hard: list[dict] = []
    suspicious: list[dict] = []
    scene_map = json.loads((ROOT / "translation" / "scene_global_zh.json").read_text(encoding="utf-8"))
    english_scene_rows = 0
    for source, target in scene_map.items():
        if not re.search(r"[A-Za-z]", source) or CYRILLIC_RE.search(source):
            continue
        english_scene_rows += 1
        audit_pair(source, target, f"scene:{source[:80]}", hard, suspicious)

    source_root = ROOT / "translation" / "textassets"
    target_root = ROOT / "translation" / "textassets_zh"
    manifest = json.loads((source_root / "manifest.json").read_text(encoding="utf-8"))
    textasset_rows = 0
    for entry in manifest:
        if "_en" not in entry["name"].lower():
            continue
        source_lines = (source_root / entry["file"]).read_text(encoding="utf-8").splitlines()
        target_lines = (target_root / entry["file"]).read_text(encoding="utf-8").splitlines()
        if len(source_lines) != len(target_lines):
            hard.append(
                {
                    "location": f"textasset:{entry['name']}",
                    "reason": "line_count_mismatch",
                    "source_lines": len(source_lines),
                    "target_lines": len(target_lines),
                }
            )
            continue
        for line_number, (source, target) in enumerate(zip(source_lines, target_lines), 1):
            textasset_rows += 1
            audit_pair(source, target, f"textasset:{entry['name']}:{line_number}", hard, suspicious)

    report = {
        "english_scene_rows": english_scene_rows,
        "english_textasset_lines": textasset_rows,
        "hard_failure_count": len(hard),
        "hard_failures": hard,
        "suspicious_count": len(suspicious),
        "suspicious": suspicious,
    }
    args.report.write_text(json.dumps(report, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(
        json.dumps(
            {key: value for key, value in report.items() if key not in {"hard_failures", "suspicious"}},
            ensure_ascii=False,
            indent=2,
        )
    )
    return 0 if not hard else 1


if __name__ == "__main__":
    raise SystemExit(main())
