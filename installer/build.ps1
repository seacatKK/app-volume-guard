param(
    [switch]$SkipPublish
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$csproj = Join-Path $root 'src\VolumeGuard.App\VolumeGuard.App.csproj'
$dist = Join-Path $root 'dist'
$iscc = Join-Path $root '_tools\nsis\nsis-3.13\makensis.exe'

$text = [IO.File]::ReadAllText($csproj, [Text.Encoding]::UTF8)
$m = [regex]::Match($text, '<Version>([^<]+)</Version>')
$version = if ($m.Success) { $m.Groups[1].Value } else { $null }
if (-not $version) { throw "无法从 csproj 读取版本号" }

if (-not $SkipPublish) {
    if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }
    & dotnet publish $csproj -c Release -o $dist
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish 失败" }
}

if (-not (Test-Path $iscc)) {
    throw "找不到 NSIS：$iscc。请先把 nsis-3.13.zip 解压到 _tools\nsis\nsis-3.13。"
}

$outDir = Join-Path $PSScriptRoot 'Output'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

Push-Location $PSScriptRoot
try {
    & $iscc "/DAPP_VERSION=$version" 'VolumeGuard.nsi'
    if ($LASTEXITCODE -ne 0) { throw "makensis 失败" }
}
finally {
    Pop-Location
}

$setup = Join-Path $outDir "VolumeGuardSetup-$version.exe"
if (-not (Test-Path $setup)) { throw "安装包没有生成：$setup" }

$item = Get-Item $setup
Write-Host ("安装包：{0}（{1:N1} MB）" -f $item.FullName, ($item.Length / 1MB))
