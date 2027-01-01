# Project Guide

## Purpose

This repository builds the Simplified Chinese patch for Mao's Legacy Steam
1.8.5 (with general IL compatibility for minor updates). The live patch
replaces the English language slot and must not ship game binaries or Unity
asset files.

## Active Workflow

- Treat `translation/textassets/*_en*.txt`,
  `translation/textassets_zh/*_en*.txt`,
  `translation/managed/managed_strings_en.tsv`,
  `translation/managed/managed_strings_en_zh.tsv`, and
  `translation/scene_global_zh.json` as the translation sources of truth.
- Do not restore the retired Russian-slot localization path. Russian TextAssets,
  old Russian managed catalogs, and early asset-patching experiments are local
  legacy material, not release inputs.
- Keep game logic values in English. Translate only at the runtime display
  boundary so buttons, saves, and event branches remain interactive.
- Preserve placeholders, rich-text tags, pipe counts, and newline counts.

## Build And Verify

One-command build, audit, whitelist check, privacy scan, and ZIP packaging
(uses ABI-matched `runtime_patch/UnityStubs/` when no local game directory is
supplied):

```bash
python tools/build_release_patch.py
```

Or with a local game directory:

```powershell
python tools\build_release_patch.py --game-dir "<game-root>"
```

Individual steps:

```powershell
dotnet build runtime_patch\MaoLegacyZh.Patcher\MaoLegacyZh.Patcher.csproj -c Release -o runtime_patch\build\patcher
dotnet build runtime_patch\MaoLegacyZh.Runtime\MaoLegacyZh.Runtime.csproj -c Release -o runtime_patch\build\runtime
python tools\build_runtime_zh_data.py --out-dir dist\data\MaoLegacyZH
python tools\audit_managed_translations.py --english
python tools\audit_visible_english.py
```

The release builder uses a strict whitelist (`MaoLegacyZh.Patcher.exe`,
`Mono.Cecil.dll`, `Mono.Cecil.Rocks.dll`, `MaoLegacyZh.Runtime.dll`,
UTF-8 BOM + CRLF `.ps1` scripts, CRLF `.cmd` launchers, and `MaoLegacyZH/`).
Verify the generated ZIP manifest, file count, SHA-256, install/uninstall
behavior, and privacy scan before upload.

## Layout

- `runtime_patch/`: runtime display hook (`MaoLegacyZh.Runtime`), IL installer
  patcher (`MaoLegacyZh.Patcher`), offline untranslated-text scanner
  (`MaoLegacyZh.Scanner`), string exporter, and compile-time Unity ABI stubs
  (`UnityStubs/`).
- `translation/`: English sources and Chinese targets.
- `tools/`: extraction, build, audit, release, and scanner packaging scripts
  (`tools/scanner/`, `tools/build_scanner_package.py`).
- `release/`: end-user installer, uninstaller, and instructions.
- `.github/workflows/build-release.yml`: cloud build & Draft Release upload.
- `.github/workflows/build-scanner.yml`: cloud build for portable Windows
  scanner (`MaoLegacyZH-Scanner.zip`).
- `dist/` and local game copies: generated or private test inputs; never commit.

## Current State

`v1.8.5-zh-CN-v3` is the current public Latest release (verified on Steam 1.8.5
Windows, incorporating 43 additional player-visible translations identified via
full local `MaoLegacyZh.Scanner` audit). Future work should triage reproducible
Issues or scanner reports, update English-source translations, rebuild via
`tools/build_release_patch.py` or GitHub Actions, and repeat install/play/uninstall
verification.
