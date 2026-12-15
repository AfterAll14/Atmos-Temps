#Requires -Version 7.4
# Inputs are the normal portable archive and the build-only WiX toolset.
# Output runs on Windows' .NET Framework, including when .NET 10 is missing.
[CmdletBinding()]
param([switch]$VerifyDownloads)
$ErrorActionPreference='Stop'
if(!$IsWindows -or ![Environment]::Is64BitProcess -or [Environment]::IsPrivilegedProcess){
    throw 'Build in a standard Windows x64 PowerShell session.'
}
$root=Split-Path -Parent $PSScriptRoot
$out=Join-Path $root 'out'
$work="$out\setup"
$msi="$work\AtmosTemps.msi"
$setup="$out\AtmosTemps-Setup-x64.exe"
$compiler="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$icon="$root\assets\AtmosTemps.ico"
[void][IO.Directory]::CreateDirectory($work)
& $compiler /nologo /langversion:5 /optimize+ /warnaserror+ /platform:x64 /target:winexe /codepage:65001 "/out:$work\Lifecycle.exe" "$PSScriptRoot\Lifecycle.cs" "$PSScriptRoot\InstallFolders.cs" "$root\src\App\StartupTask.cs"
if($LASTEXITCODE){throw 'Lifecycle compilation failed.'}
& "$PSScriptRoot\Build-Msi.ps1"
$hash=(Get-FileHash -LiteralPath $msi -Algorithm SHA512).Hash
$length=(Get-Item -LiteralPath $msi).Length
$payload='internal static class Payload { internal const string Sha512="'+$hash+'"; internal const long Bytes='+$length+'L; }'
[IO.File]::WriteAllText("$work\Payload.cs",$payload)
$parameters=@('/nologo','/langversion:5','/optimize+','/warnaserror+','/platform:x64','/codepage:65001',
    "/win32manifest:$PSScriptRoot\Setup.manifest","/win32icon:$icon","/resource:$icon,App.ico",
    "/resource:$root\LICENSE.txt,LICENSE.txt","/resource:$root\DISCLAIMER.txt,DISCLAIMER.txt",
    "$root\src\App\ProjectNotice.cs",
    "$work\Payload.cs","$PSScriptRoot\InstallOptions.cs","$root\src\App\DisplayName.cs","$root\src\App\StartupTask.cs",
    "$PSScriptRoot\DesktopRuntime.cs","$PSScriptRoot\PawnDriver.cs",
    "$PSScriptRoot\Authenticode.cs","$PSScriptRoot\Check.cs","$PSScriptRoot\Packages.cs","$PSScriptRoot\SetupWindow.cs")
& $compiler /target:winexe "/out:$work\Setup.exe" "/resource:$msi,AtmosTemps.msi" @parameters
if($LASTEXITCODE){throw 'Failed to compile the setup executable.'}

$tests="$root\tests"
& $compiler /target:exe /main:SetupTests "/out:$work\SetupTests.exe" @parameters "$PSScriptRoot\InstallFolders.cs" "$tests\SetupTests.cs" "$tests\DesktopRuntimeTest.cs" "$tests\PawnDriverTest.cs" "$tests\StartupTaskTest.cs"
if($LASTEXITCODE){throw 'Failed to compile the checks.'}
Push-Location -LiteralPath $work
try{
    $options=@("$work\Setup.exe")
    if($VerifyDownloads){
        $cache="$work\verification"
        [void][IO.Directory]::CreateDirectory($cache)
        $options+=@($cache,'--download')
    }
    & "$work\SetupTests.exe" @options
    if($LASTEXITCODE){throw 'Setup validation failed.'}
}finally{Pop-Location}
[IO.File]::Copy("$work\Setup.exe",$setup,$true)
Get-FileHash -LiteralPath $setup
