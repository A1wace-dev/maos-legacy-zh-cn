param(
    [Parameter(Mandatory = $true)]
    [string]$GameRoot
)

$ErrorActionPreference = "Stop"
$root = (Resolve-Path -LiteralPath $GameRoot).Path.TrimEnd("\")
$managed = Join-Path $root "China_Data\Managed"

if (-not (Test-Path -LiteralPath (Join-Path $root "China.exe") -PathType Leaf)) {
    throw "没有找到 China.exe。请在游戏根目录运行卸载器。"
}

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
    Write-Host "没有找到原版程序集备份。请在 Steam 验证游戏文件。" -ForegroundColor Yellow
} else {
    Write-Host "汉化已卸载，游戏存档未改动。" -ForegroundColor Green
}
