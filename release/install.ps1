param(
    [Parameter(Mandatory = $true)]
    [string]$GameRoot
)

$ErrorActionPreference = "Stop"
$root = (Resolve-Path -LiteralPath $GameRoot).Path.TrimEnd("\")
$managed = Join-Path $root "China_Data\Managed"
$support = $PSScriptRoot

if (-not (Test-Path -LiteralPath (Join-Path $root "China.exe") -PathType Leaf)) {
    throw "没有找到 China.exe。请把补丁内的文件复制到游戏根目录后再运行。"
}
if (-not (Test-Path -LiteralPath $managed -PathType Container)) {
    throw "没有找到 China_Data\Managed，游戏目录不完整。"
}
if (-not (Test-Path -LiteralPath (Join-Path $root "MaoLegacyZH\strings.map") -PathType Leaf)) {
    throw "缺少 MaoLegacyZH 汉化数据，请重新解压补丁。"
}

$expected = [ordered]@{
    "Assembly-CSharp.dll" = "6EAE07CB49D2775502AF10F3C6DDEA7681FB72748CA0426E3A2B793491C85856"
    "Assembly-CSharp-firstpass.dll" = "548FA76AE354A6163804B47EDC5E12950A39E669DF7A81F9669BFDBE449123C9"
    "NewResolutionDialog.dll" = "BCA22D90962A45D31BE19CC6303C26AA8BE24AA50A347463EBCBD4BCAB3DBBBC"
}

foreach ($name in $expected.Keys) {
    $path = Join-Path $managed $name
    $backup = "$path.original"
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "缺少 $name，无法安装。"
    }

    $currentHash = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
    if ($currentHash -eq $expected[$name]) {
        Copy-Item -LiteralPath $path -Destination $backup -Force
        continue
    }

    if (-not (Test-Path -LiteralPath $backup -PathType Leaf)) {
        throw "$name 不是 Mao's Legacy 1.8.5 原版文件，也没有可用备份。请先在 Steam 验证游戏文件。"
    }
    $backupHash = (Get-FileHash -LiteralPath $backup -Algorithm SHA256).Hash
    if ($backupHash -ne $expected[$name]) {
        throw "$name 的备份不属于 1.8.5。请移除旧补丁并在 Steam 验证游戏文件。"
    }
}

$patcher = Join-Path $support "MaoLegacyZh.Patcher.exe"
$runtime = Join-Path $support "MaoLegacyZh.Runtime.dll"
if (-not (Test-Path -LiteralPath $patcher -PathType Leaf) -or -not (Test-Path -LiteralPath $runtime -PathType Leaf)) {
    throw "补丁程序不完整，请重新解压。"
}

& $patcher $root $runtime
if ($LASTEXITCODE -ne 0) {
    throw "程序集补丁失败，退出码：$LASTEXITCODE"
}

Write-Host "汉化安装完成。游戏设置中会显示“英语”，这是汉化占用的语言槽，请保持该选项。" -ForegroundColor Green
