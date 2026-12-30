# Windows x64. Requires .NET SDK 10, Go 1.27.5, PowerShell 7, Python >= 3.10.
param([string]$Iscc,[Parameter(Mandatory)][string]$PairingEndpoint)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
if ($Iscc) { $Iscc = (Get-Command $Iscc -CommandType Application).Source }
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    if ($PairingEndpoint -notmatch '^wss://[a-zA-Z0-9.-]+/v1$') { throw 'Expected a wss:// pairing URL ending in /v1.' }
    & ./build/fetch.ps1
    & ./build/peer.ps1
    New-Item -ItemType Directory -Force -Path 'dist/1.5.0' | Out-Null
    dotnet restore src --locked-mode
    dotnet run --project test -c Release
    foreach ($rid in 'win-x64','osx-arm64','osx-x64') {
        $extra = @()
        if ($rid -eq 'win-x64') {
            $extra = @('-p:IncludeNativeLibrariesForSelfExtract=true', '-p:EnableCompressionInSingleFile=true')
        }
        dotnet publish src -c Release -r $rid --self-contained true --no-restore -o "build/$rid" -p:PublishSingleFile=true "-p:PairingEndpoint=$PairingEndpoint" @extra
        if ($LASTEXITCODE -ne 0) {throw "Build failed: $rid"}
    }
    Copy-Item -LiteralPath build/win-x64/PrismLink.exe -Destination dist/1.5.0/PrismLink.exe -Force
    if ($Iscc) {
        & $Iscc /Qp ./build/PrismLink.iss
        if ($LASTEXITCODE -ne 0) { throw 'Windows installer build failed' }
    }
    & ./build/package-mac.ps1
    @'
from pathlib import Path
from zipfile import ZipFile, ZIP_DEFLATED
from hashlib import sha256
import sys

dist = Path('dist/1.5.0')

def create(name, files):
    path = dist/name
    with ZipFile(path,"w",ZIP_DEFLATED,compresslevel=2) as z:
        for file in files:
            file = Path(file)
            assert file.is_file(),file
            z.write(file,file.name if file.parent==dist else file.as_posix())
    with ZipFile(path) as z:
        assert z.testzip() is None
        print(f"{name}: {len(z.infolist())} entries verified")

manual = ['LICENSE','PrismLink-Clash-Verge.yaml','Quickstart.md','使用说明.md','第三方组件.md',*Path('licenses').glob('*.txt')]
create('PrismLink-Windows-x64.zip',[dist/'PrismLink.exe',*manual])
create('PrismLink-source.zip',[*manual,'README.md','PrismLink-Direct.js',*Path('viewer').glob('*'),*Path('.github/workflows').glob('*.yml'),*Path('docs').glob('*.png'),'.gitignore','验收记录.md',
    *Path('src').glob('*.cs'),*Path('src').glob('*.axaml'),*Path('src').glob('*.csproj'),
    'src/packages.lock.json', *Path('src/Assets').glob('*'),*Path('design').glob('*'),
    'test/Checks.csproj','test/direct.mjs',*Path('test').glob('*.cs'),*Path('test').glob('packages.lock.json'),
    *Path('peer').glob('*.go'),'peer/go.mod','peer/go.sum','pairing/wrangler.jsonc',*Path('pairing').glob('*.mjs'),
    'pairing/README.md',
    *Path('build').glob('*.ps1'),'build/mac-assets.json','build/PrismLink.iss',
    'benchmark/Measure-AmdHevc.ps1','benchmark/本机编解码实测.md'])
outputs = [dist/'PrismLink.exe',*dist.glob('PrismLink-*.zip')]
if sys.argv[1]=='True':
    outputs.append(dist/'PrismLink-Setup-x64.exe')
with (dist/'SHA256.txt').open('w',encoding='utf-8') as output:
    for f in sorted(outputs):
        print(sha256(f.read_bytes()).hexdigest(),f.name,sep='  ',file=output)
'@ | python -I -X utf8 - ([bool]$Iscc)
    if ($LASTEXITCODE -ne 0) { throw 'Packaging failed' }
}
finally {
    Pop-Location
}
