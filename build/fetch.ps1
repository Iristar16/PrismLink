# Verified immutable inputs for the release build.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$root = Split-Path -Parent $PSScriptRoot
$cache = Join-Path $root 'cache'
New-Item -ItemType Directory -Force -Path (Join-Path $cache 'mac') | Out-Null

function Save-PrismDependency([string]$Url, [string]$File, [string]$Hash) {
    $target = Join-Path $cache $File
    if (-not (Test-Path -LiteralPath $target)) {
        Invoke-WebRequest -Uri $Url -OutFile "$target.part" -MaximumRetryCount 2
        Move-Item -LiteralPath "$target.part" -Destination $target
    }
    if ((Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash -ne $Hash) {
        throw "Unexpected hash for $File"
    }
    Write-Host "Verified $File"
}
Save-PrismDependency 'https://github.com/SunshineStream/Sunshine/releases/download/v2026.914.233613/Sunshine-Windows-AMD64-lite.zip' 'sunshine.zip' '233008e46f4c0e501a586cbfd6c4fd4a4c0d414a0b5fc7f13c070eb92ec3824b'
Save-PrismDependency 'https://github.com/moonlight-stream/moonlight-qt/releases/download/v6.2.0/MoonlightPortable-x64-6.2.0.zip' 'moonlight.zip' '6f91d268b41ed5ca8066d9d7578dc403b8db190991ff48f00b1700465f8f7ebf'
Save-PrismDependency 'https://github.com/indygreg/apple-platform-rs/releases/download/apple-codesign%2F0.29.0/apple-codesign-0.29.0-x86_64-pc-windows-msvc.zip' 'rcodesign.zip' '54bb500e2da7a8de02fcae0f331d1cac6e6d7173b4281042ff9c528ba3159aaa'
if (-not (Test-Path (Join-Path $cache 'rcodesign/*/rcodesign.exe'))) {
    Expand-Archive -LiteralPath (Join-Path $cache 'rcodesign.zip') -DestinationPath (Join-Path $cache 'rcodesign')
}
foreach($asset in Get-Content -LiteralPath (Join-Path $PSScriptRoot 'mac-assets.json') -Raw | ConvertFrom-Json) {
    Save-PrismDependency $asset.url ('mac/' + $asset.filename) $asset.hash
}
