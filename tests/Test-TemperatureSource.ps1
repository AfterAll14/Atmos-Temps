#Requires -Version 7.4
# Run from a fresh pwsh process. No package restore, driver or elevation needed.
$ErrorActionPreference = 'Stop'
Add-Type -Path "$PSScriptRoot\..\src\Sensors\TemperatureSource.cs","$PSScriptRoot\TemperatureSourceTest.cs","$PSScriptRoot\AlternativeReaders.cs"
[LibreHardwareMonitor.Hardware.TemperatureSourceTest]::Run()
Write-Output 'Temperature selection, freshness and device isolation passed on simulated devices.'
