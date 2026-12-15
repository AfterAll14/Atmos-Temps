#Requires -Version 7.4
# Exercise the packaged app off-screen. No sensor access, setup, or USB writes.
[CmdletBinding()]
param([string]$App = "$PSScriptRoot\..\out\portable")

$ErrorActionPreference = 'Stop'
$appPath = (Resolve-Path -LiteralPath $App).Path
$results = [IO.Directory]::CreateDirectory("$PSScriptRoot\..\out\test-results").FullName
& "$PSHOME\pwsh.exe" -NoProfile -File "$PSScriptRoot\Test-Disclaimer.ps1" -App $appPath -PreviewFolder $results
if($LASTEXITCODE){throw 'First-launch disclaimer checks failed.'}
foreach ($file in 'Test-TemperatureSource.ps1','Test-RenderChoices.ps1') {
    & "$PSHOME\pwsh.exe" -NoProfile -File "$PSScriptRoot\$file"
    if ($LASTEXITCODE) { throw "$file failed." }
}
foreach ($check in '--self-test','--check-accelerators') {
    & dotnet "$appPath\AtmosTemps.dll" $check
    if ($LASTEXITCODE) { throw "Atmos Temps $check failed." }
}
$controls = Start-Process -FilePath "$appPath\Lakeside\Lakeside Controls.exe" -ArgumentList '--test' -WorkingDirectory $results -WindowStyle Hidden -Wait -PassThru
if ($controls.ExitCode) { throw 'Lakeside Controls test failed.' }
& "$PSHOME\pwsh.exe" -NoProfile -File "$PSScriptRoot\Test-PcName.ps1" -App $appPath -PreviewFolder $results
if ($LASTEXITCODE) { throw 'LCD title checks failed.' }
Write-Output "Off-screen checks passed. Preview images are in $results."
