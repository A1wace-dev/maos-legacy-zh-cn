# Project Guide

## Purpose

This repository builds the Simplified Chinese beta patch for Mao's Legacy
Steam 1.8.5. The live patch replaces the English language slot and must not
ship game binaries or Unity asset files.

## Active Workflow

- Treat `translation/textassets/*_en*.txt`,
  `translation/textassets_zh/*_en*.txt`,
  `translation/managed/managed_strings_en.tsv`, and
  `translation/managed/managed_strings_en_zh.tsv` as the translation sources
  of truth.
- Do not restore the retired Russian-slot localization path. Russian TextAssets,
  old Russian managed catalogs, and early asset-patching experiments are local
  legacy material, not release inputs.
- Keep game logic values in English. Translate only at the runtime display
  boundary so buttons, saves, and event branches remain interactive.
- Preserve placeholders, rich-text tags, pipe counts, and newline counts.

## Build And Verify

```powershell
dotnet build runtime_patch\MaoLegacyZh.Patcher\MaoLegacyZh.Patcher.csproj -c Release
dotnet build runtime_patch\MaoLegacyZh.Runtime\MaoLegacyZh.Runtime.csproj -c Release -p:GameManagedDir="<game-root>\China_Data\Managed"
python tools\build_runtime_zh_data.py "<game-root>"
python tools\audit_managed_translations.py --english
python tools\audit_visible_english.py
python tools\build_release_patch.py
```

The release builder uses a strict whitelist. Verify the generated ZIP manifest,
file count, SHA-256, install/uninstall behavior, and privacy scan before upload.

## Layout

- `runtime_patch/`: runtime display hook and installer patcher.
- `translation/`: English sources and Chinese targets.
- `tools/`: extraction, build, audit, and release scripts.
- `release/`: end-user installer, uninstaller, and instructions.
- `dist/` and local game copies: generated or private test inputs; never commit.

## Current State

`v1.8.5-zh-CN-preview` is a public prerelease and remains explicitly beta.
Future work should triage reproducible Issues, translate from English, rebuild
the complete package, and repeat the install/play/uninstall verification.
