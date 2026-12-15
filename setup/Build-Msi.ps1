#Requires -Version 7.4
# Build the embedded Windows Installer database from the portable archive.
# No machine install, application launch or administrator access is needed.
[CmdletBinding()]param()
$ErrorActionPreference='Stop'
if(!$IsWindows -or ![Environment]::Is64BitProcess -or [Environment]::IsPrivilegedProcess){
    throw 'Build in a standard Windows x64 PowerShell session.'
}
$root=Split-Path -Parent $PSScriptRoot
$out=Join-Path $root 'out'
$work="$out\msi-build"
$tools="$work\wix"
foreach($dir in $work,$tools,"$out\setup","$work\files"){ [void][IO.Directory]::CreateDirectory($dir) }

# Build tools only. The same pinned upstream WiX release is used by Tauri
# https://github.com/tauri-apps/tauri/blob/dev/crates/tauri-bundler/src/bundle/windows/msi/mod.rs
$toolZip="$work\wix.zip"
if(!(Test-Path -LiteralPath $toolZip)){
    $url='https://github.com/wixtoolset/wix3/releases/download/wix3141rtm/wix314-binaries.zip'
    & curl.exe -fsSL --retry 2 --proto '=https' --proto-redir '=https' -o "$toolZip.part" $url
    if($LASTEXITCODE){throw 'WiX build tool download failed.'}
    [IO.File]::Move("$toolZip.part",$toolZip)
}
if((Get-FileHash -LiteralPath $toolZip).Hash -cne '6AC824E1642D6F7277D0ED7EA09411A508F6116BA6FAE0AA5F2C7DAA2FF43D31'){
    throw 'WiX 3.14.1 archive hash mismatch.'
}
$zip=[IO.Compression.ZipFile]::OpenRead($toolZip)
try{
    foreach($entry in $zip.Entries){
        if($entry.FullName -notmatch '^(candle\.exe(\.config)?|light\.exe(\.config)?|(wconsole|winterop|wix|Microsoft\.Deployment\.[A-Za-z.]+)\.dll|darice\.cub)$'){continue}
        $dest=Join-Path $tools $entry.Name
        if(Test-Path -LiteralPath $dest){
            $stream=$entry.Open()
            try{ $hash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) }
            finally{ $stream.Dispose() }
            if((Get-FileHash -LiteralPath $dest).Hash -ceq $hash){continue}
        }
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$dest,$true)
    }
}finally{$zip.Dispose()}

# Give every file its own key path. WiX derives stable component GUIDs from
# their target paths, regardless of ordering or additions to the archive.
$folders=@{
    ''='INSTALLFOLDER'; 'Licenses'='AppNotices'; 'Lakeside'='Lakeside'
    'Lakeside/Sim'='Simulation'; 'Lakeside/canvas'='Canvas'; 'Lakeside/Licenses'='SceneNotices'
}
$payload=[ordered]@{}
$zip=[IO.Compression.ZipFile]::OpenRead("$out\AtmosTemps-Windows-x64.zip")
try{
    $xml=@(
        '<Wix xmlns="http://schemas.microsoft.com/wix/2006/wi"><Fragment><ComponentGroup Id="AppFiles">'
        foreach($entry in $zip.Entries){
            $path=$entry.FullName
            $directory=$path.Substring(0,$path.Length-$entry.Name.Length).TrimEnd('/')
            if(!$folders.ContainsKey($directory) -or $entry.Name -notmatch '^[a-z0-9][a-z0-9 _.-]*[a-z0-9]$' -or
               $path -cne ($directory ? "$directory/$($entry.Name)" : $entry.Name) -or $payload.Contains($path)){
                throw "Unexpected payload path $path"
            }
            $source="files\"+$path.Replace('/','\')
            $local=Join-Path $work $source
            [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($local))
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$local,$true)
            $digest=[Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($path))
            $id=[Convert]::ToHexString($digest,0,12)
            $payload[$path]=[pscustomobject]@{ Id="F$id"; Hash=(Get-FileHash -LiteralPath $local).Hash }
            '<Component Id="C{0}" Guid="*" Win64="yes" Directory="{1}">' -f $id,$folders[$directory]
            '<File Id="F{0}" KeyPath="yes" Source="{1}">' -f $id,$source
            if($path -ceq 'AtmosTemps.exe'){
                '<Shortcut Id="AppShortcut" Name="Atmos Temps" Directory="ProgramMenuFolder" Advertise="yes" WorkingDirectory="INSTALLFOLDER" Icon="AtmosTemps.exe" />'
            }
            '</File>'
            if($path -ceq 'AtmosTemps.exe'){
                '<RegistryValue Root="HKLM" Key="Software\AtmosTemps\Standalone" Name="InstallFolder" Type="string" Value="[INSTALLFOLDER]" />'
            }
            '</Component>'
        }
        '</ComponentGroup></Fragment></Wix>'
    )
}finally{$zip.Dispose()}
foreach($item in 'AtmosTemps.exe','AtmosTemps.dll','AtmosTemps.runtimeconfig.json','Lakeside/node.exe','LICENSE.txt','DISCLAIMER.txt'){
    if(!$payload.Contains($item)){throw "Incomplete portable archive, missing $item."}
}
foreach($item in 'LICENSE.txt','DISCLAIMER.txt'){
    if($payload[$item].Hash -cne (Get-FileHash -LiteralPath "$root\$item").Hash){
        throw "The portable archive contains an outdated $item. Rebuild it before setup."
    }
}
$xml | Set-Content -LiteralPath "$work\Files.wxs" -Encoding utf8NoBOM

if(!(Test-Path -LiteralPath "$out\setup\Lifecycle.exe" -PathType Leaf)){
    throw 'Build the MSI helper first with Build-Setup.ps1.'
}
Push-Location -LiteralPath $work
try{
    & "$tools\candle.exe" -nologo -wx -arch x64 "-dAppExe=$($payload['AtmosTemps.exe'].Id)" "$PSScriptRoot\Msi.wxs" Files.wxs
    if($LASTEXITCODE){throw 'MSI compilation failed.'}
    # Verify the finished database directly, without invoking the Windows
    # Installer service or the action-based validation engine.
    & "$tools\light.exe" -nologo -wx -spdb -sval -out AtmosTemps.msi Msi.wixobj Files.wixobj
    if($LASTEXITCODE){throw 'MSI linking failed.'}
}finally{Pop-Location}

& "$PSScriptRoot\Msi-Test.ps1" -Work $work -Payload $payload
[IO.File]::Copy("$work\AtmosTemps.msi","$out\setup\AtmosTemps.msi",$true)
Write-Output "$out\setup\AtmosTemps.msi"
