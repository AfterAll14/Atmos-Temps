#Requires -Version 7.4
# Build the Windows x64 app and the optional installer.
[CmdletBinding()]param([switch]$PortableOnly,[switch]$VerifyDownloads)
$ErrorActionPreference='Stop'
if(!$IsWindows -or [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64'){
    throw 'Build with x64 PowerShell 7 on Windows.'
}
if([Environment]::IsPrivilegedProcess){throw 'Build from a standard user session.'}
$out=Join-Path $PSScriptRoot 'out'
$portable=Join-Path $out 'portable'
& "$PSScriptRoot\build\Restore.ps1"
& "$PSScriptRoot\build\Build-App.ps1"
& "$PSScriptRoot\build\Build-AppHost.ps1"
& "$PSScriptRoot\build\Build-Notices.ps1"
& "$PSScriptRoot\build\Build-Renderer.ps1"
Copy-Item -LiteralPath "$PSScriptRoot\QuickStart.txt" -Destination "$portable\README.txt" -Force
foreach($name in 'LICENSE.txt','DISCLAIMER.txt'){
    Copy-Item -LiteralPath "$PSScriptRoot\$name" -Destination "$portable\$name" -Force
}
$files=@(
    'LICENSE.txt','DISCLAIMER.txt',
    'README.txt','AtmosTemps.exe','AtmosTemps.dll','AtmosTemps.runtimeconfig.json',
    'LibreHardwareMonitorLib.dll','BlackSharp.Core.dll','DiskInfoToolkit.dll','HidSharp.dll',
    'libMonoPosixHelper.dll','Mono.Posix.NETStandard.dll','MonoPosixHelper.dll','RAMSPDToolkit-NDD.dll',
    'System.IO.Ports.dll','System.Management.dll','System.ServiceProcess.ServiceController.dll'
)
$scene=@(
    'encoder.node','scene.node','turbojpeg.dll','node.exe',
    'native.cjs','render.cjs','scene-fast.cjs','vector.cjs',
    'Lakeside Controls.exe','Lakeside Controls.dll','Lakeside Controls.runtimeconfig.json',
    'Sim\digits.png','Sim\glass.png','Sim\houses.js','Sim\lake.js','Sim\game.js',
    'Sim\residents.js','Sim\emergency.js','canvas\geometry.js','canvas\index.js',
    'canvas\js-binding.js','canvas\load-image.js','canvas\skia.win32-x64-msvc.node',
    'Licenses\AppHost-LICENSE.TXT','Licenses\AppHost-THIRD-PARTY-NOTICES.TXT',
    'Licenses\Canvas.txt','Licenses\LICENSE.md','Licenses\Node-LICENSE.txt',
    'Licenses\NOTICE.txt','Licenses\README.ijg'
)
foreach($item in $scene){
    $relative="Lakeside\$item"
    $dest=Join-Path $portable $relative
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dest))
    Copy-Item -LiteralPath "$out\renderer\$relative" -Destination $dest -Force
    $files+=$relative
}
$notices=@(Get-ChildItem -LiteralPath "$portable\Licenses" -File | Where-Object Extension -In '.txt','.md')
if(!$notices.Count){throw 'No library notices found.'}
foreach($file in $notices){$files+="Licenses\$($file.Name)"}

$exe=Start-Process -FilePath "$portable\AtmosTemps.exe" -WorkingDirectory $portable -WindowStyle Hidden -ArgumentList '--self-test' -Wait -PassThru
if($exe.ExitCode){throw 'The packaged app failed the off-screen test.'}
$temp=Join-Path $out ([IO.Path]::GetRandomFileName())
$destination=Join-Path $out 'AtmosTemps-Windows-x64.zip'
try {
    $archive=[IO.Compression.ZipFile]::Open($temp,'Create')
    try {
        foreach($item in $files){
            $source=Join-Path $portable $item
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$source,$item.Replace('\','/'))
        }
    }finally{$archive.Dispose()}
    [IO.File]::Move($temp,$destination,$true)
}finally{[IO.File]::Delete($temp)}
Get-FileHash -LiteralPath $destination
if(!$PortableOnly){
    & "$PSScriptRoot\setup\Build-Setup.ps1" -VerifyDownloads:$VerifyDownloads
}
