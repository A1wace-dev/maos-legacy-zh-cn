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

$support = Normalize-DirPath $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($GameRoot)) {
    if ((Split-Path -Leaf $support) -ieq "_MaoLegacyZhPatch") {
        $root = Normalize-DirPath (Split-Path -Parent $support)
    } else {
        $root = $support
    }
} else {
    $root = Normalize-DirPath $GameRoot
}

Write-Host "游戏目录：$root" -ForegroundColor Cyan

if (-not (Test-Path -LiteralPath (Join-Path $root "China.exe") -PathType Leaf)) {
    throw "没有找到 China.exe（检查路径：$root）。请在游戏根目录运行卸载器。"
}

$running = Get-Process -Name "China" -ErrorAction SilentlyContinue
if ($running) {
    throw "检测到游戏 China.exe 正在运行。请先完全关闭游戏后再卸载汉化补丁。"
}

$managed = Join-Path $root "China_Data\Managed"
$restored = 0
foreach ($name in @("Assembly-CSharp.dll", "Assembly-CSharp-firstpass.dll", "NewResolutionDialog.dll")) {
    $path = Join-Path $managed $name
    $backup = "$path.original"
    if (Test-Path -LiteralPath $backup -PathType Leaf) {
        Copy-Item -LiteralPath $backup -Destination $path -Force
        Remove-Item -LiteralPath $backup -Force
        $restored++
    }
}

$runtime = Join-Path $managed "MaoLegacyZh.Runtime.dll"
if (Test-Path -LiteralPath $runtime -PathType Leaf) {
    Remove-Item -LiteralPath $runtime -Force
}

$data = Join-Path $root "MaoLegacyZH"
if (Test-Path -LiteralPath $data -PathType Container) {
    Remove-Item -LiteralPath $data -Recurse -Force
}

if ($restored -eq 0) {
    Write-Host "没有找到原版程序集备份。如游戏仍显示汉化或异常，请在 Steam 验证游戏文件完整性。" -ForegroundColor Yellow
} else {
    Write-Host "汉化已卸载（已恢复 $restored 个原版程序集），NewData 存档未改动。" -ForegroundColor Green
}
