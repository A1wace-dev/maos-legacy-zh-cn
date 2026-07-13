from __future__ import annotations

import argparse
import base64
import csv
import hashlib
import json
import re
from collections import Counter
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
MANAGED_DIR = ROOT / "translation" / "managed"
EXPORT_PATH = MANAGED_DIR / "managed_strings_ru.tsv"
TRANSLATION_PATH = MANAGED_DIR / "managed_strings_zh.tsv"
PENDING_PATH = MANAGED_DIR / "managed_strings_pending.jsonl"
REPORT_PATH = MANAGED_DIR / "managed-translation-report.json"
MANUAL_PATH = MANAGED_DIR / "manual_overrides_zh.json"
MANUAL_ID_PATH = MANAGED_DIR / "manual_overrides_by_id_zh.json"
GAME_ASSEMBLIES = {
    "Assembly-CSharp.dll",
    "Assembly-CSharp-firstpass.dll",
    "NewResolutionDialog.dll",
}
HAN_RE = re.compile(r"[\u3400-\u9fff]")
CYRILLIC_RE = re.compile(r"[\u0400-\u052f]")
PLACEHOLDER_RE = re.compile(r"\{[^{}]+\}|%[0-9$+\-.]*[a-zA-Z]")
RICH_TEXT_RE = re.compile(r"</?[a-zA-Z][^>]*>")


def decode(value: str) -> str:
    return base64.b64decode(value).decode("utf-8")


def encode(value: str) -> str:
    return base64.b64encode(value.encode("utf-8")).decode("ascii")


def stable_id(value: str) -> str:
    return hashlib.sha256(value.encode("utf-8")).hexdigest()[:24]


def read_export() -> list[dict[str, str]]:
    with EXPORT_PATH.open("r", encoding="utf-8", newline="") as handle:
        rows = list(csv.DictReader(handle, delimiter="\t"))
    for row in rows:
        source = decode(row["base64_source"])
        if row["id"] != stable_id(source):
            raise ValueError(f"managed string ID mismatch: {row['id']}")
        row["source"] = source
    return rows


def read_reuse_map() -> dict[str, tuple[str, str]]:
    mapping: dict[str, tuple[str, str]] = {}

    scene_path = ROOT / "translation" / "scene_global_zh.json"
    if scene_path.is_file():
        for source, target in json.loads(scene_path.read_text(encoding="utf-8")).items():
            if source and target and source != target and HAN_RE.search(target):
                mapping.setdefault(source, (target, "scene_global"))

    save_map_path = ROOT / "translation" / "save_string_map.tsv"
    if save_map_path.is_file():
        with save_map_path.open("r", encoding="utf-8", newline="") as handle:
            for row in csv.reader(handle, delimiter="\t"):
                if len(row) >= 2 and row[0] and row[1] and HAN_RE.search(row[1]):
                    mapping.setdefault(row[0], (row[1], "save_string_map"))
    return mapping


def read_existing() -> dict[str, dict[str, str]]:
    if not TRANSLATION_PATH.is_file():
        return {}
    with TRANSLATION_PATH.open("r", encoding="utf-8", newline="") as handle:
        rows = list(csv.DictReader(handle, delimiter="\t"))
    result: dict[str, dict[str, str]] = {}
    for row in rows:
        if not row.get("id") or not row.get("base64_source") or not row.get("base64_target"):
            continue
        source = decode(row["base64_source"])
        target = decode(row["base64_target"])
        if stable_id(source) != row["id"]:
            continue
        row["source"] = source
        row["target"] = target
        result[row["id"]] = row
    return result


def read_manual_overrides() -> dict[str, str]:
    if not MANUAL_PATH.is_file():
        return {}
    values = json.loads(MANUAL_PATH.read_text(encoding="utf-8"))
    if not isinstance(values, dict):
        raise ValueError(f"manual overrides must be a JSON object: {MANUAL_PATH}")
    return {
        str(source): str(target)
        for source, target in values.items()
        if source and target
    }


def read_manual_id_overrides() -> dict[str, str]:
    if not MANUAL_ID_PATH.is_file():
        return {}
    values = json.loads(MANUAL_ID_PATH.read_text(encoding="utf-8"))
    if not isinstance(values, dict):
        raise ValueError(f"manual ID overrides must be a JSON object: {MANUAL_ID_PATH}")
    return {
        str(item_id): str(target)
        for item_id, target in values.items()
        if item_id and target
    }


def with_original_whitespace(source: str, stripped_target: str) -> str:
    leading_length = len(source) - len(source.lstrip())
    trailing_length = len(source) - len(source.rstrip())
    leading = source[:leading_length]
    trailing = source[len(source) - trailing_length :] if trailing_length else ""
    return leading + stripped_target + trailing


def quality_issues(source: str, target: str) -> list[str]:
    issues: list[str] = []
    if not target:
        issues.append("empty_target")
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
    return issues


def build() -> dict[str, object]:
    MANAGED_DIR.mkdir(parents=True, exist_ok=True)
    exported = read_export()
    reuse_map = read_reuse_map()
    existing = read_existing()
    manual_overrides = read_manual_overrides()
    manual_id_overrides = read_manual_id_overrides()
    game_rows = [
        row
        for row in exported
        if set(filter(None, row["assemblies"].split(";"))) & GAME_ASSEMBLIES
    ]

    output: list[dict[str, str]] = []
    pending: list[dict[str, object]] = []
    issues: list[dict[str, object]] = []
    provenance_counts: Counter[str] = Counter()

    for row in sorted(game_rows, key=lambda item: item["id"]):
        source = row["source"]
        current = existing.get(row["id"])
        target = ""
        status = "pending"
        provenance = ""
        notes = ""

        manual_target = manual_id_overrides.get(row["id"])
        manual_provenance = "manual_override_id"
        if manual_target is None:
            manual_target = manual_overrides.get(source)
            manual_provenance = "manual_override"
        if manual_target is not None:
            target = manual_target
            status = "reviewed"
            provenance = manual_provenance
        elif current is not None and current["source"] == source:
            target = current["target"]
            status = current.get("status") or "translated"
            provenance = current.get("provenance") or "existing"
            notes = current.get("notes") or ""
        else:
            reused = reuse_map.get(source)
            if reused is None and source != source.strip():
                stripped = reuse_map.get(source.strip())
                if stripped is not None:
                    reused = (with_original_whitespace(source, stripped[0]), stripped[1] + ":trimmed")
            if reused is not None:
                target, provenance = reused
                status = "reused"

        entry_issues = quality_issues(source, target) if target else []
        if entry_issues:
            issues.append({"id": row["id"], "issues": entry_issues, "source": source})
            status = "needs_review"

        if target:
            provenance_counts[provenance] += 1
        else:
            pending.append(
                {
                    "id": row["id"],
                    "source": source,
                    "length": len(source),
                    "occurrences": int(row["occurrences"]),
                    "assemblies": row["assemblies"].split(";"),
                    "contexts": row["contexts"].split(";"),
                    "placeholders": PLACEHOLDER_RE.findall(source),
                    "rich_text": bool(RICH_TEXT_RE.search(source)),
                }
            )

        output.append(
            {
                "id": row["id"],
                "base64_source": row["base64_source"],
                "base64_target": encode(target) if target else "",
                "status": status,
                "provenance": provenance,
                "notes": notes,
            }
        )

    with TRANSLATION_PATH.open("w", encoding="utf-8", newline="") as handle:
        writer = csv.DictWriter(
            handle,
            fieldnames=["id", "base64_source", "base64_target", "status", "provenance", "notes"],
            delimiter="\t",
            lineterminator="\n",
        )
        writer.writeheader()
        writer.writerows(output)

    with PENDING_PATH.open("w", encoding="utf-8", newline="\n") as handle:
        for item in sorted(pending, key=lambda value: (value["length"], value["id"])):
            handle.write(json.dumps(item, ensure_ascii=False) + "\n")

    report: dict[str, object] = {
        "exported_cyrillic_strings": len(exported),
        "game_owned_strings": len(game_rows),
        "framework_strings_excluded": len(exported) - len(game_rows),
        "translated": len(game_rows) - len(pending),
        "pending": len(pending),
        "pending_characters": sum(item["length"] for item in pending),
        "quality_issue_rows": len(issues),
        "provenance": dict(sorted(provenance_counts.items())),
        "quality_issues": issues,
    }
    REPORT_PATH.write_text(
        json.dumps(report, ensure_ascii=False, indent=2) + "\n",
        encoding="utf-8",
    )
    return report


def main() -> int:
    parser = argparse.ArgumentParser(description="Build the managed Russian-to-Chinese translation catalog.")
    parser.parse_args()
    print(json.dumps(build(), ensure_ascii=False, indent=2))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
