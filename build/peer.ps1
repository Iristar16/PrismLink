# Build the three native, single-session transport executables.
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
$root=Split-Path -Parent $PSScriptRoot
$priorGoOS=$env:GOOS
$priorGoArch=$env:GOARCH
$priorCGO=$env:CGO_ENABLED
Push-Location (Join-Path $root 'peer')
try {
    $env:CGO_ENABLED='0'
    $env:GOOS='windows'
    $env:GOARCH='amd64'
    go mod verify
    go test ./... -count=1 -timeout 45s
    go test -c -o ../cache/peer-test.exe
    foreach($rid in 'win-x64','osx-arm64','osx-x64') {
        $env:GOOS=if($rid -eq 'win-x64'){'windows'}else{'darwin'}
        $env:GOARCH=if($rid -eq 'osx-arm64'){'arm64'}else{'amd64'}
        $name=if($rid -eq 'win-x64'){'PrismPeer.exe'}else{'PrismPeer'}
        $dir=New-Item -ItemType Directory -Path "../cache/peers/$rid" -Force
        go build -mod=readonly -buildvcs=false -trimpath -ldflags '-s -w' -o (Join-Path $dir.FullName $name) .
        if ($LASTEXITCODE -ne 0) { throw "Failed to build $rid transport" }
    }
}
finally {
    $env:GOOS=$priorGoOS
    $env:GOARCH=$priorGoArch
    $env:CGO_ENABLED=$priorCGO
    Pop-Location
}
