from __future__ import annotations

import argparse
import base64
import csv
import json
import re
import time
import urllib.error
import urllib.request
from collections import Counter
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
CATALOG_PATH = ROOT / "translation" / "managed" / "managed_strings_zh.tsv"
EXPORT_PATH = ROOT / "translation" / "managed" / "managed_strings_ru.tsv"
PROGRESS_PATH = ROOT / "translation" / "managed" / "managed-translation-progress.json"
REJECTED_PATH = ROOT / "translation" / "managed" / "managed_translation_rejected.jsonl"
HAN_RE = re.compile(r"[\u3400-\u9fff]")
CYRILLIC_RE = re.compile(r"[\u0400-\u052f]")
PLACEHOLDER_RE = re.compile(r"\{[^{}]+\}|%[0-9$+\-.]*[a-zA-Z]")
RICH_TEXT_RE = re.compile(r"</?[a-zA-Z][^>]*>")


SYSTEM_PROMPT = """你是专业的俄语游戏本地化译者。把输入中的俄语准确翻译成简体中文。
游戏是政治历史模拟游戏 Mao's Legacy，术语应简洁、自然、一致。
必须遵守：
1. 只翻译 text 字段，不改 id。
2. 原样保留所有 {0}、{1} 等占位符、% 格式符和 <color=...> 等富文本标签。
3. 保持每个 text 的换行数和竖线 | 数量完全不变；竖线是界面分段符。
4. 不保留任何西里尔字母；人名和地名用常见中文译名或音译。
5. 不解释、不删节、不概括，不添加原文没有的信息。
6. code_context 只用于判断界面和缩写含义，不需要翻译或输出。即使原文是缩写，也要根据上下文译成中文含义，不要改写成拉丁字母缩写。
7. 返回严格符合给定 JSON schema 的对象。"""

ENGLISH_SYSTEM_PROMPT = """你是专业的英语游戏本地化译者。把输入中的英语准确翻译成简体中文。
游戏是政治历史模拟游戏 Mao's Legacy，术语应简洁、自然、一致。
必须遵守：
1. 只翻译 text 字段，不改 id。
2. 原样保留所有 {0}、{1} 等占位符、% 格式符和 <color=...> 等富文本标签。
3. 保持每个 text 的换行数和竖线 | 数量完全不变；竖线是界面分段符。
4. 人名、地名、政党和历史术语使用常见中文译名；必要的通行缩写可以保留。
5. 不解释、不删节、不概括，不添加原文没有的信息。
6. code_context 只用于判断界面和缩写含义，不需要翻译或输出。
7. 即使输入像内部名称，也给出简洁中文显示名；程序逻辑不会使用译文。
8. 返回严格符合给定 JSON schema 的对象。"""


def decode(value: str) -> str:
    return base64.b64decode(value).decode("utf-8")


def encode(value: str) -> str:
    return base64.b64encode(value.encode("utf-8")).decode("ascii")


def load_catalog() -> list[dict[str, str]]:
    with CATALOG_PATH.open("r", encoding="utf-8", newline="") as handle:
        return list(csv.DictReader(handle, delimiter="\t"))


def load_contexts() -> dict[str, str]:
    with EXPORT_PATH.open("r", encoding="utf-8", newline="") as handle:
        rows = csv.DictReader(handle, delimiter="\t")
        return {row["id"]: row.get("contexts", "") for row in rows}


def save_catalog(rows: list[dict[str, str]]) -> None:
    temporary = CATALOG_PATH.with_suffix(".tsv.tmp")
    with temporary.open("w", encoding="utf-8", newline="") as handle:
        writer = csv.DictWriter(
            handle,
            fieldnames=["id", "base64_source", "base64_target", "status", "provenance", "notes"],
            delimiter="\t",
            lineterminator="\n",
        )
        writer.writeheader()
        writer.writerows(rows)
    temporary.replace(CATALOG_PATH)


def outer_whitespace(value: str) -> tuple[str, str]:
    leading = re.match(r"^\s*", value).group(0)
    trailing = re.search(r"\s*$", value).group(0)
    return leading, trailing


def restore_outer_whitespace(source: str, target: str) -> str:
    leading, trailing = outer_whitespace(source)
    return leading + target.strip() + trailing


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
    if source.count("|") != target.count("|"):
        issues.append("pipe_count_mismatch")
    if source.count("\n") != target.count("\n"):
        issues.append("newline_count_mismatch")
    return issues


def response_schema(ids: list[str]) -> dict[str, object]:
    return {
        "type": "json_schema",
        "json_schema": {
            "name": "managed_translations",
            "strict": True,
            "schema": {
                "type": "object",
                "properties": {
                    "translations": {
                        "type": "array",
                        "minItems": len(ids),
                        "maxItems": len(ids),
                        "items": {
                            "type": "object",
                            "properties": {
                                "id": {"type": "string", "enum": ids},
                                "text": {"type": "string"},
                            },
                            "required": ["id", "text"],
                            "additionalProperties": False,
                        },
                    }
                },
                "required": ["translations"],
                "additionalProperties": False,
            },
        },
    }


def request_translation(
    endpoint: str,
    items: list[dict[str, str]],
    timeout: int,
    retry_note: str = "",
) -> dict[str, str]:
    ids = [item["id"] for item in items]
    user_payload = {
        "items": [
            {"id": item["id"], "text": item["source"], "code_context": item.get("context", "")}
            for item in items
        ]
    }
    user_text = json.dumps(user_payload, ensure_ascii=False)
    if retry_note:
        user_text = "上次输出未通过校验：" + retry_note + "。请严格修正。\n" + user_text

    source_characters = sum(len(item["source"]) for item in items)
    body = {
        "model": "Qwen3-8B-Q4_K_M.gguf",
        "messages": [
            {"role": "system", "content": SYSTEM_PROMPT},
            {"role": "user", "content": "/no_think\n" + user_text},
        ],
        "temperature": 0,
        "max_tokens": min(7000, max(768, int(source_characters * 1.35) + 384)),
        "response_format": response_schema(ids),
    }
    request = urllib.request.Request(
        endpoint.rstrip("/") + "/v1/chat/completions",
        data=json.dumps(body, ensure_ascii=False).encode("utf-8"),
        headers={"Content-Type": "application/json"},
        method="POST",
    )
    with urllib.request.urlopen(request, timeout=timeout) as response:
        payload = json.loads(response.read().decode("utf-8"))
    content = payload["choices"][0]["message"]["content"]
    parsed = json.loads(content)
    translations = parsed.get("translations")
    if not isinstance(translations, list):
        raise ValueError("response has no translations array")
    result: dict[str, str] = {}
    for translation in translations:
        item_id = translation.get("id")
        text = translation.get("text")
        if item_id in ids and isinstance(text, str):
            result[item_id] = text
    if set(result) != set(ids):
        raise ValueError("response IDs do not match request IDs")
    return result


def make_batches(items: list[dict[str, str]], maximum_items: int, maximum_characters: int):
    batch: list[dict[str, str]] = []
    characters = 0
    for item in items:
        item_characters = len(item["source"])
        if batch and (len(batch) >= maximum_items or characters + item_characters > maximum_characters):
            yield batch
            batch = []
            characters = 0
        batch.append(item)
        characters += item_characters
    if batch:
        yield batch


def append_rejected(
    items: list[dict[str, str]],
    reason: str,
    targets: dict[str, str] | None = None,
) -> None:
    with REJECTED_PATH.open("a", encoding="utf-8", newline="\n") as handle:
        for item in items:
            handle.write(
                json.dumps(
                    {
                        "id": item["id"],
                        "reason": reason,
                        "source": item["source"],
                        "candidate": (targets or {}).get(item["id"], ""),
                    },
                    ensure_ascii=False,
                )
                + "\n"
            )


def write_progress(total: int, completed: int, failed: int, started_at: float) -> None:
    payload = {
        "total_selected": total,
        "completed": completed,
        "failed": failed,
        "remaining": total - completed - failed,
        "elapsed_seconds": round(time.time() - started_at, 1),
    }
    PROGRESS_PATH.write_text(json.dumps(payload, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


def translate(args: argparse.Namespace) -> int:
    rows = load_catalog()
    contexts = load_contexts()
    rows_by_id = {row["id"]: row for row in rows}
    pending = [
        {
            "id": row["id"],
            "source": decode(row["base64_source"]),
            "context": contexts.get(row["id"], ""),
        }
        for row in rows
        if not row.get("base64_target")
    ]
    pending.sort(key=lambda item: (len(item["source"]), item["id"]))
    if args.limit:
        pending = pending[: args.limit]

    total = len(pending)
    completed = 0
    failed = 0
    started_at = time.time()
    write_progress(total, completed, failed, started_at)

    for batch_number, batch in enumerate(
        make_batches(pending, args.batch_items, args.batch_characters),
        1,
    ):
        remaining = list(batch)
        accepted: dict[str, str] = {}
        last_targets: dict[str, str] = {}
        last_error = ""

        for attempt in range(1, args.retries + 1):
            try:
                result = request_translation(
                    args.endpoint,
                    remaining,
                    args.timeout,
                    last_error if attempt > 1 else "",
                )
                rejected: list[dict[str, str]] = []
                reasons: list[str] = []
                for item in remaining:
                    target = restore_outer_whitespace(item["source"], result[item["id"]])
                    last_targets[item["id"]] = target
                    issues = quality_issues(item["source"], target)
                    if issues:
                        rejected.append(item)
                        reasons.append(item["id"] + ":" + ",".join(issues))
                    else:
                        accepted[item["id"]] = target
                remaining = rejected
                last_error = "; ".join(reasons)
                if not remaining:
                    break
            except (urllib.error.URLError, TimeoutError, ValueError, KeyError, json.JSONDecodeError) as exception:
                last_error = type(exception).__name__ + ": " + str(exception)
                time.sleep(min(5 * attempt, 15))

        for item_id, target in accepted.items():
            row = rows_by_id[item_id]
            row["base64_target"] = encode(target)
            row["status"] = "translated"
            row["provenance"] = args.provenance
            row["notes"] = ""
        completed += len(accepted)

        if remaining:
            append_rejected(
                remaining,
                last_error or "translation failed validation",
                last_targets,
            )
            failed += len(remaining)

        save_catalog(rows)
        write_progress(total, completed, failed, started_at)
        print(
            f"batch={batch_number} accepted={len(accepted)} failed={len(remaining)} "
            f"completed={completed}/{total}",
            flush=True,
        )

    return 0 if failed == 0 else 1


def main() -> int:
    parser = argparse.ArgumentParser(description="Translate managed Russian strings with a local llama.cpp server.")
    parser.add_argument("--english", action="store_true")
    parser.add_argument("--endpoint", default="http://127.0.0.1:8192")
    parser.add_argument("--limit", type=int, default=0)
    parser.add_argument("--batch-items", type=int, default=12)
    parser.add_argument("--batch-characters", type=int, default=2800)
    parser.add_argument("--retries", type=int, default=3)
    parser.add_argument("--timeout", type=int, default=600)
    parser.add_argument("--provenance", default="Qwen3-8B-Q4_K_M-local")
    args = parser.parse_args()
    if args.english:
        global CATALOG_PATH, EXPORT_PATH, PROGRESS_PATH, REJECTED_PATH, SYSTEM_PROMPT
        CATALOG_PATH = ROOT / "translation" / "managed" / "managed_strings_en_zh.tsv"
        EXPORT_PATH = ROOT / "translation" / "managed" / "managed_strings_en.tsv"
        PROGRESS_PATH = ROOT / "translation" / "managed" / "managed-english-translation-progress.json"
        REJECTED_PATH = ROOT / "translation" / "managed" / "managed_english_translation_rejected.jsonl"
        SYSTEM_PROMPT = ENGLISH_SYSTEM_PROMPT
    return translate(args)


if __name__ == "__main__":
    raise SystemExit(main())
