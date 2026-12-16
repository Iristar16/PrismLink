#requires -Version 7.2
# Synthetic video only. Does not capture the desktop or start a network stream.
$ErrorActionPreference = 'Stop'
$ffmpeg = (Get-Command ffmpeg.exe -CommandType Application).Source
$base = @('-nostdin','-hide_banner','-nostats','-loglevel','verbose','-benchmark',
          '-xerror','-init_hw_device','d3d11va=amd:,vendor_id=0x1002')
$clip = Join-Path $PSScriptRoot ("hevc-" + [guid]::NewGuid() + ".mp4")

function Invoke-PrismBenchmark([string[]]$Options) {
    $trace = (& $ffmpeg @base @Options 2>&1 | ForEach-Object { $_.ToString() }) -join "`n"
    if ($LASTEXITCODE -ne 0 -or $trace -notmatch 'Using device 1002:') { throw $trace }
    return $trace
}

function Get-PrismDuration([string]$Trace, [int]$Frames) {
    if ($Trace -notmatch "\b$Frames frames encoded; $Frames packets muxed" -or
        $Trace -notmatch 'rtime=([0-9.]+)s') { throw $Trace }
    return [double]::Parse($Matches[1],[cultureinfo]::InvariantCulture)
}

& $ffmpeg -version | Select-Object -First 1
foreach ($case in @(
    @{Mode='3840x2160'; Rate=120; Mbps=120},
    @{Mode='3840x2160'; Rate=60;  Mbps=80},
    @{Mode='2560x1440'; Rate=120; Mbps=70}
)) {
    $size = $case.Mode
    $fps = $case.Rate
    $rate = "$($case.Mbps)M"
    $frames = $fps * 6
    Write-Host "Testing $size @ $fps FPS, $rate bit/s"
    $source = @('-filter_hw_device','amd','-f','lavfi','-i',"testsrc2=s=${size}:r=$fps,format=nv12",
                '-vf','hwupload','-frames:v',$frames,'-fps_mode','passthrough')
    try {
        $baseline = Invoke-PrismBenchmark ($source + @('-f','null','-'))
        $baselineTime = Get-PrismDuration $baseline $frames
        $encoded = Invoke-PrismBenchmark ($source + @('-c:v','hevc_amf','-usage','ultralowlatency',
            '-quality','speed','-profile:v','main','-profile_tier','high','-g',$fps,'-rc','cbr',
            '-b:v',$rate,'-maxrate',$rate,'-skip_frame','0','-f','mp4',$clip))
        if ($encoded -notmatch 'AMF via D3D11' -or $encoded -notmatch 'with hevc_amf encoder') { throw $encoded }
        $encodeTime = Get-PrismDuration $encoded $frames
        $decode = @('-hwaccel','d3d11va','-hwaccel_device','amd','-hwaccel_output_format','d3d11',
                    '-i',$clip,'-fps_mode','passthrough')
        $times = foreach ($run in 1..2) {
            $decoded = Invoke-PrismBenchmark ($decode + @('-f','null','-'))
            if ($decoded -notmatch "pixfmt:d3d11 " -or
                $decoded -notmatch "\b$frames frames decoded; 0 decode errors") { throw $decoded }
            Get-PrismDuration $decoded $frames
        }
        # This separate pass downloads a frame to sample its pixels. It is never timed.
        $sample = Invoke-PrismBenchmark ($decode + @('-vf','hwdownload,format=nv12,scale=384:216:flags=neighbor',
            '-f','framehash','-hash','CRC32','-'))
        $hashes = $sample -split "`n" | Where-Object { $_ -match '^0,' } |
            ForEach-Object { $_.Split(',')[-1].Trim() } | Sort-Object -Unique
        if ($hashes.Count -ne $frames) { throw "Expected $frames distinct samples. Got $($hashes.Count)." }
        [pscustomobject]@{
            Adapter = [regex]::Match($decoded,'Using device .*').Value
            Mode = "$size @ $fps"
            Frames = $frames
            DistinctSamples = $hashes.Count
            AvgMbps = [math]::Round((Get-Item -LiteralPath $clip).Length * 8 / 6e6, 1)
            SourceSeconds = $baselineTime
            SourceFps = [math]::Round($frames / $baselineTime, 1)
            EncodeSeconds = $encodeTime
            EncodeFps = [math]::Round($frames / $encodeTime, 1)
            DecodeSeconds = $times -join ', '
            DecodeFps = ($times | ForEach-Object { [math]::Round($frames / $_, 1) }) -join ', '
        }
    } finally {
        if (Test-Path -LiteralPath $clip) { Remove-Item -LiteralPath $clip }
    }
}
