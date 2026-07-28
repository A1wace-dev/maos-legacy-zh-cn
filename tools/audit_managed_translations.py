from __future__ import annotations

import argparse
import base64
import csv
import json
import re
from collections import Counter, defaultdict
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
MANAGED = ROOT / "translation" / "managed"
EXPORT_PATH = MANAGED / "managed_strings_ru.tsv"
CATALOG_PATH = MANAGED / "managed_strings_zh.tsv"
REPORT_PATH = MANAGED / "managed-translation-audit.json"
GAME_ASSEMBLIES = {
    "Assembly-CSharp.dll",
    "Assembly-CSharp-firstpass.dll",
    "NewResolutionDialog.dll",
}
HAN_RE = re.compile(r"[\u3400-\u9fff]")
CYRILLIC_RE = re.compile(r"[\u0400-\u052f]")
PLACEHOLDER_RE = re.compile(r"\{[^{}]+\}|%[0-9$+\-.]*[a-zA-Z]")
RICH_TEXT_RE = re.compile(r"</?[a-zA-Z][^>]*>")
META_PHRASES = (
    "无法翻译",
    "不能翻译",
    "未提供原文",
    "原文",
    "译文",
    "作为人工智能",
)


def decode(value: str) -> str:
    return base64.b64decode(value).decode("utf-8")


def hard_issues(source: str, target: str) -> list[str]:
    issues: list[str] = []
    if not target:
        issues.append("untranslated")
    if source == target:
        issues.append("unchanged")
    if not HAN_RE.search(target):
        issues.append("no_chinese")
    if CYRILLIC_RE.search(target):
        issues.append("cyrillic_remaining")
    if Counter(PLACEHOLDER_RE.findall(source)) != Counter(PLACEHOLDER_RE.findall(target)):
        issues.append("placeholder_mismatch")
    if Counter(RICH_TEXT_RE.findall(source)) != Counter(RICH_TEXT_RE.findall(target)):
        issues.append("rich_text_mismatch")
    if source.count("|") != target.count("|"):
        issues.append("pipe_count_mismatch")
    if source.count("\n") != target.count("\n"):
        issues.append("newline_count_mismatch")
    return issues


def main() -> int:
    parser = argparse.ArgumentParser(description="Audit managed Chinese translations.")
    parser.add_argument("--english", action="store_true")
    args = parser.parse_args()
    export_path = MANAGED / "managed_strings_en.tsv" if args.english else EXPORT_PATH
    catalog_path = MANAGED / "managed_strings_en_zh.tsv" if args.english else CATALOG_PATH
    report_path = MANAGED / "managed-english-translation-audit.json" if args.english else REPORT_PATH

    with export_path.open("r", encoding="utf-8", newline="") as handle:
        exported = list(csv.DictReader(handle, delimiter="\t"))
    with catalog_path.open("r", encoding="utf-8", newline="") as handle:
        catalog = list(csv.DictReader(handle, delimiter="\t"))

    game_export = {
        row["id"]: row
        for row in exported
        if set(filter(None, row["assemblies"].split(";"))) & GAME_ASSEMBLIES
    }
    catalog_by_id = {row["id"]: row for row in catalog}
    hard_failures: list[dict[str, object]] = []
    suspicious: list[dict[str, object]] = []
    targets: defaultdict[str, list[tuple[str, str]]] = defaultdict(list)
    provenance: Counter[str] = Counter()

    missing_ids = sorted(set(game_export) - set(catalog_by_id))
    unexpected_ids = sorted(set(catalog_by_id) - set(game_export))
    for item_id, export_row in sorted(game_export.items()):
        row = catalog_by_id.get(item_id)
        if row is None:
            continue
        source = decode(export_row["base64_source"])
        target_value = row.get("base64_target") or ""
        target = decode(target_value) if target_value else ""
        issues = hard_issues(source, target)
        if issues:
            hard_failures.append({"id": item_id, "issues": issues, "source": source})
            continue

        provenance[row.get("provenance") or "unknown"] += 1
        targets[target].append((item_id, source))
        reasons: list[str] = []
        if len(source) >= 100 and len(target) < max(12, len(source) * 0.08):
            reasons.append("target_unusually_short")
        if len(target) > max(80, len(source) * 3.5):
            reasons.append("target_unusually_long")
        if any(phrase in target for phrase in META_PHRASES):
            reasons.append("translation_meta_language")
        if args.english and len(source) >= 80:
            plain_target = RICH_TEXT_RE.sub("", target)
            latin_count = len(re.findall(r"[A-Za-z]", plain_target))
            han_count = len(HAN_RE.findall(plain_target))
            if latin_count > max(24, han_count * 0.2):
                reasons.append("excessive_english_remaining")
        if reasons:
            suspicious.append(
                {
                    "id": item_id,
                    "reasons": reasons,
                    "source_length": len(source),
                    "target_length": len(target),
                    "source": source,
                    "target": target,
                }
            )

    for target, items in targets.items():
        long_items = [(item_id, source) for item_id, source in items if len(source) >= 80]
        distinct_sources = {source for _, source in long_items}
        if len(distinct_sources) >= 3:
            suspicious.append(
                {
                    "ids": [item_id for item_id, _ in long_items],
                    "reasons": ["same_target_for_distinct_long_sources"],
                    "target": target,
                }
            )

    report = {
        "game_owned_exported": len(game_export),
        "catalog_rows": len(catalog),
        "missing_ids": missing_ids,
        "unexpected_ids": unexpected_ids,
        "hard_failure_count": len(hard_failures) + len(missing_ids) + len(unexpected_ids),
        "hard_failures": hard_failures,
        "suspicious_count": len(suspicious),
        "suspicious": suspicious,
        "provenance": dict(sorted(provenance.items())),
    }
    report_path.write_text(
        json.dumps(report, ensure_ascii=False, indent=2) + "\n",
        encoding="utf-8",
    )
    print(json.dumps({key: value for key, value in report.items() if key not in {"hard_failures", "suspicious"}}, ensure_ascii=False, indent=2))
    return 0 if report["hard_failure_count"] == 0 else 1


if __name__ == "__main__":
    raise SystemExit(main())
