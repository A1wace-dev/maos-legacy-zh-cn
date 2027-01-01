param(
    [Parameter(Mandatory = $false)]
    [string]$GameRoot = ""
)

$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

function Normalize-DirPath([string]$RawPath) {
    if ([string]::IsNullOrWhiteSpace($RawPath)) {
        return ""
    }
    $clean = $RawPath.Trim().Trim('"')
    while ($clean.Length -gt 3 -and ($clean.EndsWith("\") -or $clean.EndsWith("/"))) {
        $clean = $clean.Substring(0, $clean.Length - 1)
    }
    if ($clean.Length -eq 2 -and $clean[1] -eq ':') {
        $clean = $clean + "\"
    }
    return [System.IO.Path]::GetFullPath($clean).TrimEnd("\", "/")
}

function Find-SteamGameRoot {
    $candidates = New-Object System.Collections.Generic.List[string]
    $candidates.Add("C:\Program Files (x86)\Steam\steamapps\common\Mao's Legacy")
    $candidates.Add("C:\Program Files\Steam\steamapps\common\Mao's Legacy")

    foreach ($regPath in @("HKCU:\Software\Valve\Steam", "HKLM:\SOFTWARE\WOW6432Node\Valve\Steam")) {
        try {
            $props = Get-ItemProperty -Path $regPath -ErrorAction SilentlyContinue
            $steamPath = if ($props.SteamPath) { $props.SteamPath } elseif ($props.InstallPath) { $props.InstallPath } else { "" }
            if ($steamPath) {
                $steamRoot = Normalize-DirPath ($steamPath -replace "/", "\")
                $candidates.Add((Join-Path $steamRoot "steamapps\common\Mao's Legacy"))
                $vdf = Join-Path $steamRoot "steamapps\libraryfolders.vdf"
                if (Test-Path -LiteralPath $vdf -PathType Leaf) {
                    $vdfText = Get-Content -LiteralPath $vdf -Raw -Encoding UTF8 -ErrorAction SilentlyContinue
                    foreach ($m in [regex]::Matches($vdfText, '"path"\s+"([^"]+)"')) {
                        $lib = $m.Groups[1].Value -replace '\\\\', '\'
                        $candidates.Add((Join-Path $lib "steamapps\common\Mao's Legacy"))
                    }
                }
            }
        } catch {
            # Ignore registry errors
        }
    }

    foreach ($cand in $candidates) {
        if (-not [string]::IsNullOrWhiteSpace($cand) -and (Test-Path -LiteralPath (Join-Path $cand "China.exe") -PathType Leaf)) {
            return (Normalize-DirPath $cand)
        }
    }
    return ""
}

$support = Normalize-DirPath $PSScriptRoot
$toolRoot = if ((Split-Path -Leaf $support) -ieq "_MaoLegacyZhScanner") {
    Normalize-DirPath (Split-Path -Parent $support)
} else {
    $support
}

$root = ""
if (-not [string]::IsNullOrWhiteSpace($GameRoot)) {
    $root = Normalize-DirPath $GameRoot
} elseif (Test-Path -LiteralPath (Join-Path $toolRoot "China.exe") -PathType Leaf) {
    $root = $toolRoot
} else {
    $detected = Find-SteamGameRoot
    if ($detected) {
        Write-Host "已自动检测到 Steam 游戏目录：$detected" -ForegroundColor Cyan
        $root = $detected
    } else {
        Write-Host "未自动找到 China.exe。请将游戏根目录拖入此窗口（或直接粘贴路径）后按回车：" -ForegroundColor Yellow
        $inputPath = Read-Host "游戏目录"
        $root = Normalize-DirPath $inputPath
    }
}

if (-not (Test-Path -LiteralPath (Join-Path $root "China.exe") -PathType Leaf)) {
    throw "在该路径未找到 China.exe：$root"
}

$scanner = Join-Path $support "MaoLegacyZh.Scanner.exe"
$cecil = Join-Path $support "Mono.Cecil.dll"
foreach ($bin in @($scanner, $cecil)) {
    if (-not (Test-Path -LiteralPath $bin -PathType Leaf)) {
        throw "扫描工具组件缺失：$bin"
    }
}

Get-ChildItem -LiteralPath $support -File -ErrorAction SilentlyContinue | ForEach-Object {
    Unblock-File -LiteralPath $_.FullName -ErrorAction SilentlyContinue
}

$dataDir = Join-Path $root "MaoLegacyZH"
if (-not (Test-Path -LiteralPath (Join-Path $dataDir "strings.map") -PathType Leaf)) {
    $bundledData = Join-Path $toolRoot "MaoLegacyZH"
    if (Test-Path -LiteralPath (Join-Path $bundledData "strings.map") -PathType Leaf) {
        $dataDir = $bundledData
    } else {
        throw "未找到 MaoLegacyZH\strings.map。请先安装 v2 汉化补丁，或确保扫描工具与 MaoLegacyZH 目录同级。"
    }
}

$outDir = Join-Path $toolRoot "MaoLegacyZH_ScanReport"
Write-Host "游戏目录：$root" -ForegroundColor Cyan
Write-Host "词库目录：$dataDir" -ForegroundColor Cyan
Write-Host "输出目录：$outDir" -ForegroundColor Cyan
Write-Host ""

& $scanner $root $outDir $dataDir
if ($LASTEXITCODE -ne 0) {
    throw "扫描失败，退出码：$LASTEXITCODE"
}

Write-Host ""
Write-Host "扫描完成！你可以打开 $outDir 查看 untranslated_report.txt，" -ForegroundColor Green
Write-Host "或直接把 untranslated_report.json 发给我用于一键补齐漏译（不含任何游戏文件或个人路径）。" -ForegroundColor Green
