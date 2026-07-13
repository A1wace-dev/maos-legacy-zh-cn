from __future__ import annotations

import base64
import csv
import hashlib
import json
import re
from collections import Counter, defaultdict
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
MANAGED = ROOT / "translation" / "managed"
METHODS_PATH = MANAGED / "managed_methods_literals.jsonl"
EXPORT_PATH = MANAGED / "managed_strings_en.tsv"
CATALOG_PATH = MANAGED / "managed_strings_en_zh.tsv"
PENDING_PATH = MANAGED / "managed_strings_en_pending.jsonl"
REPORT_PATH = MANAGED / "managed-english-translation-report.json"
MANUAL_PATH = MANAGED / "manual_overrides_en_zh.json"
MANUAL_ID_PATH = MANAGED / "manual_overrides_en_by_id_zh.json"
GAME_ASSEMBLIES = {
    "Assembly-CSharp.dll",
    "Assembly-CSharp-firstpass.dll",
    "NewResolutionDialog.dll",
}
LATIN_RE = re.compile(r"[A-Za-z]")
HAN_RE = re.compile(r"[\u3400-\u9fff]")
CYRILLIC_RE = re.compile(r"[\u0400-\u052f]")
PLACEHOLDER_RE = re.compile(r"\{[^{}]+\}|%[0-9$+\-.]*[a-zA-Z]")
RICH_TEXT_RE = re.compile(r"</?[a-zA-Z][^>]*>")
NON_DISPLAY_LITERALS = {
    "i ", "ra ", "en", "ru", "iron", "data", "Data", "Text",
    "name", "desc", "icon", "title", "newway", "endway", "data14",
    "save_diff", "titleresult", "language", "COUNT", "If (1)",
    "dd.MM.yyyy HH:mm",
    "%; </color>",
}


def encode(value: str) -> str:
    return base64.b64encode(value.encode("utf-8")).decode("ascii")


def decode(value: str) -> str:
    return base64.b64decode(value).decode("utf-8")


def stable_id(value: str) -> str:
    return hashlib.sha256(value.encode("utf-8")).hexdigest()[:24]


def is_english_candidate(value: str) -> bool:
    stripped = value.strip()
    if value in NON_DISPLAY_LITERALS or not stripped:
        return False
    if stripped.startswith("_") or RICH_TEXT_RE.fullmatch(stripped):
        return False
    if re.search(r"(?:^|_)(?:Part|Traits|Doctr|Country|Party|polit|new|old|StartModiefs)", stripped):
        if "_" in stripped or "{" in stripped:
            return False
    if stripped.lower().startswith(("http://", "https://", "www.")):
        return False
    if "https://" in stripped and re.fullmatch(r"(?:</?[^>]+>)*https://[^<]+(?:</?[^>]+>)*", stripped):
        return False
    return bool(
        value
        and LATIN_RE.search(value)
        and not CYRILLIC_RE.search(value)
        and "Ð" not in value
        and "Ñ" not in value
    )


def read_existing() -> dict[str, dict[str, str]]:
    if not CATALOG_PATH.is_file():
        return {}
    with CATALOG_PATH.open("r", encoding="utf-8", newline="") as handle:
        rows = csv.DictReader(handle, delimiter="\t")
        return {
            row["id"]: row
            for row in rows
            if row.get("id") and row.get("base64_source") and row.get("base64_target")
        }


def read_reuse_map() -> dict[str, tuple[str, str]]:
    mapping: dict[str, tuple[str, str]] = {}

    manifest_path = ROOT / "translation" / "textassets" / "manifest.json"
    if manifest_path.is_file():
        manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
        for entry in manifest:
            name = entry["name"].lower()
            if "_en" not in name:
                continue
            source_path = ROOT / "translation" / "textassets" / entry["file"]
            target_path = ROOT / "translation" / "textassets_zh" / entry["file"]
            if not source_path.is_file() or not target_path.is_file():
                continue
            source_lines = source_path.read_text(encoding="utf-8").splitlines()
            target_lines = target_path.read_text(encoding="utf-8").splitlines()
            if len(source_lines) != len(target_lines):
                continue
            for source, target in zip(source_lines, target_lines):
                if source and target and source != target and HAN_RE.search(target):
                    mapping.setdefault(source, (target, "english_textasset"))

    scene_path = ROOT / "translation" / "scene_global_zh.json"
    if scene_path.is_file():
        for source, target in json.loads(scene_path.read_text(encoding="utf-8")).items():
            if (
                is_english_candidate(source)
                and target
                and source != target
                and HAN_RE.search(target)
            ):
                mapping.setdefault(source, (target, "scene_global"))

    save_path = ROOT / "translation" / "save_string_map.tsv"
    if save_path.is_file():
        with save_path.open("r", encoding="utf-8", newline="") as handle:
            for row in csv.reader(handle, delimiter="\t"):
                if (
                    len(row) >= 2
                    and is_english_candidate(row[0])
                    and HAN_RE.search(row[1])
                ):
                    mapping.setdefault(row[0], (row[1], "save_string_map"))
    return mapping


def read_manual_overrides() -> dict[str, str]:
    if not MANUAL_PATH.is_file():
        return {}
    values = json.loads(MANUAL_PATH.read_text(encoding="utf-8"))
    if not isinstance(values, dict):
        raise ValueError(f"manual English overrides must be an object: {MANUAL_PATH}")
    return {str(source): str(target) for source, target in values.items() if source and target}


def read_manual_id_overrides() -> dict[str, str]:
    if not MANUAL_ID_PATH.is_file():
        return {}
    values = json.loads(MANUAL_ID_PATH.read_text(encoding="utf-8"))
    if not isinstance(values, dict):
        raise ValueError(f"manual English ID overrides must be an object: {MANUAL_ID_PATH}")
    return {str(item_id): str(target) for item_id, target in values.items() if item_id and target}


def quality_issues(source: str, target: str) -> list[str]:
    issues: list[str] = []
    if not target:
        return ["empty_target"]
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


def build() -> dict[str, object]:
    occurrences: Counter[str] = Counter()
    composition_occurrences: Counter[str] = Counter()
    assemblies: defaultdict[str, set[str]] = defaultdict(set)
    contexts: defaultdict[str, set[str]] = defaultdict(set)

    with METHODS_PATH.open("r", encoding="utf-8") as handle:
        for line in handle:
            row = json.loads(line)
            assembly = row["assembly"]
            if assembly not in GAME_ASSEMBLIES:
                continue
            context = f"{row['type']}::{row['method'].split('::')[-1]}"
            for literal in row["literals"]:
                source = literal["value"]
                if not is_english_candidate(source):
                    continue
                occurrences[source] += 1
                if literal.get("used_in_composition"):
                    composition_occurrences[source] += 1
                assemblies[source].add(assembly)
                contexts[source].add(context)

    sources = sorted(occurrences, key=stable_id)
    with EXPORT_PATH.open("w", encoding="utf-8", newline="") as handle:
        writer = csv.DictWriter(
            handle,
            fieldnames=[
                "id", "base64_source", "length", "occurrences",
                "composition_occurrences", "assemblies", "contexts",
                "placeholders", "rich_text",
            ],
            delimiter="\t",
            lineterminator="\n",
        )
        writer.writeheader()
        for source in sources:
            writer.writerow(
                {
                    "id": stable_id(source),
                    "base64_source": encode(source),
                    "length": len(source),
                    "occurrences": occurrences[source],
                    "composition_occurrences": composition_occurrences[source],
                    "assemblies": ";".join(sorted(assemblies[source])),
                    "contexts": ";".join(sorted(contexts[source])),
                    "placeholders": ";".join(PLACEHOLDER_RE.findall(source)),
                    "rich_text": int(bool(RICH_TEXT_RE.search(source))),
                }
            )

    existing = read_existing()
    reuse = read_reuse_map()
    manual = read_manual_overrides()
    manual_by_id = read_manual_id_overrides()
    output: list[dict[str, str]] = []
    pending: list[dict[str, object]] = []
    issues: list[dict[str, object]] = []
    provenance: Counter[str] = Counter()

    for source in sources:
        item_id = stable_id(source)
        target = ""
        status = "pending"
        source_provenance = ""
        current = existing.get(item_id)
        if item_id in manual_by_id:
            target = manual_by_id[item_id]
            status = "reviewed"
            source_provenance = "manual_override_en_id"
        elif source in manual:
            target = manual[source]
            status = "reviewed"
            source_provenance = "manual_override_en"
        elif current and decode(current["base64_source"]) == source:
            target = decode(current["base64_target"])
            status = current.get("status") or "translated"
            source_provenance = current.get("provenance") or "existing"
        elif source in reuse:
            target, source_provenance = reuse[source]
            status = "reused"

        row_issues = quality_issues(source, target) if target else []
        if row_issues:
            issues.append({"id": item_id, "issues": row_issues, "source": source})
            target = ""
            status = "pending"
            source_provenance = ""

        if target:
            provenance[source_provenance] += 1
        else:
            pending.append(
                {
                    "id": item_id,
                    "source": source,
                    "length": len(source),
                    "occurrences": occurrences[source],
                    "assemblies": sorted(assemblies[source]),
                    "contexts": sorted(contexts[source]),
                    "placeholders": PLACEHOLDER_RE.findall(source),
                    "rich_text": bool(RICH_TEXT_RE.search(source)),
                }
            )

        output.append(
            {
                "id": item_id,
                "base64_source": encode(source),
                "base64_target": encode(target) if target else "",
                "status": status,
                "provenance": source_provenance,
                "notes": "",
            }
        )

    with CATALOG_PATH.open("w", encoding="utf-8", newline="") as handle:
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

    report = {
        "english_game_strings": len(sources),
        "occurrences": sum(occurrences.values()),
        "translated": len(sources) - len(pending),
        "pending": len(pending),
        "pending_characters": sum(item["length"] for item in pending),
        "composition_strings": sum(1 for source in sources if composition_occurrences[source]),
        "quality_issue_rows_reset_to_pending": len(issues),
        "provenance": dict(sorted(provenance.items())),
    }
    REPORT_PATH.write_text(json.dumps(report, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    return report


if __name__ == "__main__":
    print(json.dumps(build(), ensure_ascii=False, indent=2))
