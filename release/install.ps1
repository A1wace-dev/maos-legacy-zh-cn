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

$chinaExe = Join-Path $root "China.exe"
if (-not (Test-Path -LiteralPath $chinaExe -PathType Leaf)) {
    $parentRoot = Split-Path -Parent $root
    if ($parentRoot -and (Test-Path -LiteralPath (Join-Path $parentRoot "China.exe") -PathType Leaf)) {
        throw "当前目录没有找到 China.exe，但在上一级目录找到了游戏本体。请把压缩包内全部文件和文件夹直接复制到 $parentRoot（与 China.exe 同级），不要多套一层子文件夹。"
    }
    throw "没有找到 China.exe（检查路径：$root）。请把补丁压缩包内的全部文件和文件夹复制到游戏根目录后再运行。"
}

$running = Get-Process -Name "China" -ErrorAction SilentlyContinue
if ($running) {
    throw "检测到游戏 China.exe 正在运行。请先完全关闭游戏后再安装汉化补丁。"
}

$managed = Join-Path $root "China_Data\Managed"
if (-not (Test-Path -LiteralPath $managed -PathType Container)) {
    throw "没有找到 China_Data\Managed，游戏目录不完整。"
}

$dataDir = Join-Path $root "MaoLegacyZH"
$requiredData = @("strings.map", "fragments.map", "anchors.map", "textassets.map")
foreach ($file in $requiredData) {
    $dataFile = Join-Path $dataDir $file
    if (-not (Test-Path -LiteralPath $dataFile -PathType Leaf)) {
        throw "缺少汉化数据文件 MaoLegacyZH\$file。请确认下载的是 GitHub Releases 中的正式补丁压缩包，并已完整解压。"
    }
}
if (-not (Test-Path -LiteralPath (Join-Path $dataDir "TextAssets") -PathType Container)) {
    throw "缺少汉化文本目录 MaoLegacyZH\TextAssets，请重新完整解压补丁压缩包。"
}

$patcher = Join-Path $support "MaoLegacyZh.Patcher.exe"
$cecil = Join-Path $support "Mono.Cecil.dll"
$cecilRocks = Join-Path $support "Mono.Cecil.Rocks.dll"
$runtime = Join-Path $support "MaoLegacyZh.Runtime.dll"
foreach ($bin in @($patcher, $cecil, $cecilRocks, $runtime)) {
    if (-not (Test-Path -LiteralPath $bin -PathType Leaf)) {
        throw "补丁核心组件缺失：$bin。请重新解压正式发布包。"
    }
}

$known185 = [ordered]@{
    "Assembly-CSharp.dll"           = "6EAE07CB49D2775502AF10F3C6DDEA7681FB72748CA0426E3A2B793491C85856"
    "Assembly-CSharp-firstpass.dll" = "548FA76AE354A6163804B47EDC5E12950A39E669DF7A81F9669BFDBE449123C9"
    "NewResolutionDialog.dll"       = "BCA22D90962A45D31BE19CC6303C26AA8BE24AA50A347463EBCBD4BCAB3DBBBC"
}

$allKnownExact = $true
foreach ($name in $known185.Keys) {
    $dllPath = Join-Path $managed $name
    if (-not (Test-Path -LiteralPath $dllPath -PathType Leaf)) {
        throw "缺少游戏程序集 $name，无法安装。请先在 Steam 验证游戏文件完整性。"
    }
    $backupPath = "$dllPath.original"
    $currentHash = (Get-FileHash -LiteralPath $dllPath -Algorithm SHA256).Hash
    if ($currentHash -eq $known185[$name]) {
        continue
    }
    if ((Test-Path -LiteralPath $backupPath -PathType Leaf) -and ((Get-FileHash -LiteralPath $backupPath -Algorithm SHA256).Hash -eq $known185[$name])) {
        continue
    }
    $allKnownExact = $false
}

if ($allKnownExact) {
    Write-Host "已校验：Mao's Legacy 1.8.5 原版程序集。" -ForegroundColor DarkGreen
} else {
    Write-Host "提示：检测到当前程序集哈希与预设 1.8.5 样本不同（可能是 32/64 位构建差异或新版更新），将启用通用 IL 兼容模式安装并自动备份原版。" -ForegroundColor Yellow
}

# 自动解除浏览器下载 ZIP 可能附带的 Mark-of-the-Web 锁定，防止 .NET 拦截 DLL 加载
Get-ChildItem -LiteralPath $support -File -ErrorAction SilentlyContinue | ForEach-Object {
    Unblock-File -LiteralPath $_.FullName -ErrorAction SilentlyContinue
}

& $patcher $root $runtime
if ($LASTEXITCODE -ne 0) {
    throw "程序集补丁失败，退出码：$LASTEXITCODE。如游戏已安装其他修改 DLL 的模组，请先在 Steam 验证游戏文件后重试。"
}

Write-Host ""
Write-Host "汉化安装完成！" -ForegroundColor Green
Write-Host "说明：游戏设置页中语言显示为“英语”属于正常现象（补丁占用英文语言槽），请保持该选项不要切换。" -ForegroundColor Cyan
