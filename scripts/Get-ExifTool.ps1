<#
.SYNOPSIS
  Downloads the current Windows build of ExifTool (64-bit) from exiftool.org and installs it into a folder as
  exiftool.exe + exiftool_files\ (the layout PhotoTools looks for next to PhotoTools.exe).
.PARAMETER Destination
  Target folder, e.g. publish\win-x64\exiftool. Created when missing.
.PARAMETER Version
  ExifTool version (e.g. 13.10). Default: the current one from https://exiftool.org/ver.txt.
#>
param(
    [Parameter(Mandatory = $true)][string]$Destination,
    [string]$Version = ""
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"

function Invoke-WithRetry([scriptblock]$Action) {
    for ($i = 1; $i -le 4; $i++) {
        try { return & $Action }
        catch {
            if ($i -eq 4) { throw }
            Write-Host "Attempt $i failed: $($_.Exception.Message); retrying"
            Start-Sleep -Seconds (2 * $i)
        }
    }
}

if (-not $Version) {
    try {
        $Version = (Invoke-WithRetry { Invoke-WebRequest -Uri "https://exiftool.org/ver.txt" -UseBasicParsing -TimeoutSec 30 }).Content.Trim()
    }
    catch {
        # exiftool.org is sometimes unreachable from CI: ask SourceForge (the official mirror) for the latest release.
        Write-Host "exiftool.org did not answer ($($_.Exception.Message)); asking SourceForge for the current version"
        $best = Invoke-WithRetry { Invoke-RestMethod -Uri "https://sourceforge.net/projects/exiftool/best_release.json" -UserAgent "PhotoTools-build" -TimeoutSec 30 }
        if ($best.release.filename -notmatch '(\d+\.\d+)') { throw "Cannot find the ExifTool version in SourceForge's answer: $($best.release.filename)" }
        $Version = $Matches[1]
    }
}
Write-Host "ExifTool $Version"

$work = Join-Path ([System.IO.Path]::GetTempPath()) "exiftool-$Version-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path $work | Out-Null
try {
    $zip = Join-Path $work "exiftool.zip"
    $urls = @(
        "https://exiftool.org/exiftool-${Version}_64.zip",
        "https://sourceforge.net/projects/exiftool/files/exiftool-${Version}_64.zip/download"
    )
    $downloaded = $false
    foreach ($url in $urls) {
        try {
            Invoke-WithRetry { Invoke-WebRequest -Uri $url -OutFile $zip -UseBasicParsing -UserAgent "PhotoTools-build" } | Out-Null
            $downloaded = $true
            break
        }
        catch { Write-Host "Download from $url failed: $($_.Exception.Message)" }
    }
    if (-not $downloaded) { throw "Could not download ExifTool $Version" }

    Expand-Archive -Path $zip -DestinationPath (Join-Path $work "x")
    $exe = Get-ChildItem -Path (Join-Path $work "x") -Recurse -Filter "exiftool(-k).exe" | Select-Object -First 1
    if (-not $exe) { $exe = Get-ChildItem -Path (Join-Path $work "x") -Recurse -Filter "exiftool*.exe" | Select-Object -First 1 }
    if (-not $exe) { throw "No exiftool executable in the package" }
    $files = Join-Path $exe.DirectoryName "exiftool_files"
    if (-not (Test-Path $files)) { throw "No exiftool_files folder next to $($exe.FullName)" }

    New-Item -ItemType Directory -Force -Path $Destination | Out-Null
    Copy-Item $exe.FullName (Join-Path $Destination "exiftool.exe") -Force
    Copy-Item $files $Destination -Recurse -Force
    $readme = Get-ChildItem -Path $exe.DirectoryName -Filter "README*" | Select-Object -First 1
    if ($readme) { Copy-Item $readme.FullName (Join-Path $Destination "README-ExifTool.txt") -Force }

    $reported = & (Join-Path $Destination "exiftool.exe") -ver
    Write-Host "Installed ExifTool $reported to $Destination"
    if ($LASTEXITCODE -ne 0) { throw "exiftool.exe -ver failed" }
}
finally {
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
