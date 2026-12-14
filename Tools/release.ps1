# ゲームとランチャーを作り、GitHub に Release として出す。
#   .\Tools\release.ps1 -Version v0.2.0 -Notes "変更点…"            (下書き)
#   .\Tools\release.ps1 -Version v0.2.0 -Notes "…" -Publish        (公開)
# 必要: gh(ログイン済み)、Unity 6000.3.27f1、.NET SDK 9
param(
    [Parameter(Mandatory)] [string] $Version,
    [string] $Notes = "",
    [switch] $Publish,
    [switch] $Prerelease,
    [switch] $SkipGame,
    [string] $Unity = "D:\Unity\Editor\6000.3.27f1\Editor\Unity.exe"
)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root "Builds\Release"
New-Item -ItemType Directory -Force $out | Out-Null

if (-not $SkipGame) {
    Write-Host "ゲームを作っています(Unity)…"
    $log = Join-Path $out "build.log"
    & $Unity -batchmode -quit -projectPath $root -executeMethod ISA.World.Editor.ReleaseBuilder.Build -version $Version -logFile $log | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Unity のビルドに失敗しました: $log" }
}

$zip = Join-Path $out "ISA-JTS-Windows.zip"
if (Test-Path $zip) { Remove-Item $zip }
Compress-Archive -Path (Join-Path $out "game\*") -DestinationPath $zip -CompressionLevel Optimal
(Get-FileHash $zip -Algorithm SHA256).Hash.ToLower() + "  ISA-JTS-Windows.zip" | Set-Content -Encoding ascii "$zip.sha256"

Write-Host "ランチャーを作っています…"
$launcher = Join-Path $out "launcher"
dotnet publish (Join-Path $root "Launcher\ISALauncher.csproj") -c Release -o $launcher -p:PublishSingleFile=true -r win-x64 --self-contained false | Out-Host
if ($LASTEXITCODE -ne 0) { throw "ランチャーのビルドに失敗しました" }
$lzip = Join-Path $out "ISA-JTS-Launcher.zip"
if (Test-Path $lzip) { Remove-Item $lzip }
Compress-Archive -Path (Join-Path $launcher "*") -DestinationPath $lzip

$args = @("release", "create", $Version, $zip, "$zip.sha256", $lzip, "--title", "ISA JTS $Version", "--notes", $Notes)
if (-not $Publish) { $args += "--draft" }
if ($Prerelease) { $args += "--prerelease" }
gh @args
