#Requires -Version 7.4
# Locked win-x64 runtime assets for a .NET 10 Windows Desktop app without a .NET SDK.
# All assembly paths below are implementations, never NuGet reference assemblies.
# DiskInfoToolkit's BlackSharp.Core 1.0.7 satisfies RAMSPDToolkit-NDD's >= 1.0.4.
# System.IO.FileSystem.AccessControl and System.CodeDom are in the shared frameworks.
# runtime.native.System.IO.Ports has no Windows assets.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
if (!$IsWindows -or [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64') {
    throw 'Use Windows x64 PowerShell.'
}
if ([Environment]::IsPrivilegedProcess) { throw 'Restore as a standard user.' }
$cache = Join-Path (Split-Path $PSScriptRoot) 'out\nuget'
$app = Join-Path (Split-Path $PSScriptRoot) 'out\portable'
[void][IO.Directory]::CreateDirectory($cache)
[void][IO.Directory]::CreateDirectory($app)

# Package, version, SHA-256 of the entire .nupkg, asset paths.
$packages = Get-Content -LiteralPath "$PSScriptRoot\packages.txt"
foreach ($row in $packages) {
    if(!$row.Trim()){continue}
    $id, $version, $hash, $assets = $row.Trim().Split(' ')
    $id = $id.ToLowerInvariant()
    $name = "$id.$version.nupkg"
    $archive = Join-Path $cache $name
    if (!(Test-Path -LiteralPath $archive) -or (Get-FileHash -LiteralPath $archive).Hash -cne $hash) {
        $url = "https://api.nuget.org/v3-flatcontainer/$id/$version/$name"
        $temp = Join-Path $cache ([IO.Path]::GetRandomFileName())
        try {
            Invoke-WebRequest -Uri $url -OutFile $temp -TimeoutSec 45
            if ((Get-FileHash -LiteralPath $temp).Hash -cne $hash) { throw "NuGet hash mismatch for $name" }
            [IO.File]::Move($temp, $archive, $true)
        } finally { [IO.File]::Delete($temp) }
    }
    $zip = [IO.Compression.ZipFile]::OpenRead($archive)
    try {
        foreach ($asset in $assets) {
            $entry = $zip.GetEntry($asset)
            if (!$entry) { throw "Missing $asset in $name" }
            $stream = $entry.Open()
            try { $digest = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) }
            finally { $stream.Dispose() }
            $dest = Join-Path $app $entry.Name
            if (!(Test-Path -LiteralPath $dest) -or (Get-FileHash -LiteralPath $dest).Hash -cne $digest) {
                $temp = Join-Path $cache ([IO.Path]::GetRandomFileName())
                try {
                    [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$temp)
                    if ((Get-FileHash -LiteralPath $temp).Hash -cne $digest) { throw "Extraction failed for $asset" }
                    [IO.File]::Move($temp,$dest,$true)
                } finally { [IO.File]::Delete($temp) }
            }
        }
    } finally { $zip.Dispose() }
}
Write-Host "Verified LibreHardwareMonitorLib 0.9.6 and win-x64 dependencies in $app"
