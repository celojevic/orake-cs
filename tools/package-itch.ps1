# Packages the browser client for itch.io (an HTML game, uploaded as a zip): the AOT publish of Orake.Client.Web,
# set to play on Player.IO (the world room, and the game files in GameFS). Writes out/orake-itch.zip.
#   powershell -File tools/package-itch.ps1 [-NoPublish]
param([switch]$NoPublish)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$web = Join-Path $root 'out/web/wwwroot'
$stage = Join-Path $root 'out/itch'
$zip = Join-Path $root 'out/orake-itch.zip'

if (-not $NoPublish) {
    dotnet publish (Join-Path $root 'src/Orake.Client.Web') -c Release -o (Join-Path $root 'out/web') -nologo
    if ($LASTEXITCODE -ne 0) { throw 'publish failed' }
}

if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
Copy-Item $web $stage -Recurse
# itch.io serves files as they are, so the precompressed copies are only dead weight.
Get-ChildItem $stage -Recurse -Include *.br, *.gz | Remove-Item

$index = Join-Path $stage 'index.html'
$html = [IO.File]::ReadAllText($index)
$html = $html.Replace('<meta name="orake-options" content="" />', '<meta name="orake-options" content="playerio" />')
if ($html -notmatch 'content="playerio"') { throw 'index.html has no orake-options meta tag' }
[IO.File]::WriteAllText($index, $html)

if (Test-Path $zip) { Remove-Item $zip }
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip
$count = (Get-ChildItem $stage -Recurse -File).Count
Write-Host "Wrote $zip ($count files, $([math]::Round((Get-Item $zip).Length / 1MB, 1)) MB)"
