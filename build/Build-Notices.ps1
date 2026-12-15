#Requires -Version 7.4
# Run after Restore.ps1. Package only the pinned .NET dependencies.
$ErrorActionPreference = 'Stop'
$cache = Join-Path (Split-Path $PSScriptRoot) 'out\notices'
$out = Join-Path (Split-Path $PSScriptRoot) 'out\portable\Licenses'
foreach ($dir in $cache,$out) { [void][IO.Directory]::CreateDirectory($dir) }

# For packages without a bundled license, cache the corresponding source file
# by digest. Always verify before copying, including on offline rebuilds.
function Copy-SourceNotice([string]$name, [string]$url, [string]$hash) {
    $file = Join-Path $cache $hash
    if (!(Test-Path -LiteralPath $file) -or (Get-FileHash -LiteralPath $file).Hash -cne $hash) {
        $temp = Join-Path $cache ([IO.Path]::GetRandomFileName())
        try {
            Invoke-WebRequest -Uri $url -OutFile $temp -TimeoutSec 45
            if ((Get-FileHash -LiteralPath $temp).Hash -cne $hash) { throw "Unexpected license content from $url" }
            [IO.File]::Move($temp,$file,$true)
        } finally { [IO.File]::Delete($temp) }
    }
    Copy-Item -LiteralPath $file -Destination (Join-Path $out $name) -Force
}

# The nuspec provides the authors and commit for each pinned library.
# Explicit package names prevent unrelated or older cache entries from shipping.
$packages = [ordered]@{}
foreach($row in Get-Content -LiteralPath "$PSScriptRoot\packages.txt"){
    $package,$version,$digest,$assets = $row.Split(' ')
    $packages["$package.$version"]=$digest
}
$mpl = @{
    'LibreHardwareMonitorLib' = '1F256ECAD192880510E84AD60474EAB7589218784B9A50BC7CEEE34C2B91F1D5'
    'BlackSharp.Core' = 'C6C0FB1AB8557F8A068689CDB4522BFD09E01B6CC853F5AA9AA3F7C141C2F67C'
    'DiskInfoToolkit' = '3F3D9E0024B1921B067D6F7F88DEB4A60CBE7A78E76C64E3F1D7FC3B779B9D04'
    'RAMSPDToolkit-NDD' = '3F3D9E0024B1921B067D6F7F88DEB4A60CBE7A78E76C64E3F1D7FC3B779B9D04'
}
$index = foreach ($item in $packages.GetEnumerator()) {
    $file = Join-Path (Split-Path $PSScriptRoot) "out\nuget\$($item.Key.ToLowerInvariant()).nupkg"
    if (!(Test-Path -LiteralPath $file) -or (Get-FileHash -LiteralPath $file).Hash -cne $item.Value) {
        throw "Run Restore.ps1 to restore $($item.Key)."
    }
    $zip = [IO.Compression.ZipFile]::OpenRead($file)
    try {
        $spec = $zip.Entries | Where-Object Name -Like '*.nuspec'
        $reader = [IO.StreamReader]::new($spec.Open())
        try { $meta = ([xml]$reader.ReadToEnd()).package.metadata }
        finally { $reader.Dispose() }
        $id = $meta.id
        $version = $meta.version
        if ("$id.$version" -ne $item.Key) { throw "Unexpected package $id $version" }
        $license = "$id-LICENSE.txt"
        $terms = $meta.license.InnerText
        $repo = $meta.repository.url
        $commit = $meta.repository.commit
        $source = "$repo/tree/$commit"
        $raw = "$($repo -replace '^https://github.com/', 'https://raw.githubusercontent.com/')/$commit"
        $notices = "$id-THIRD-PARTY-NOTICES.txt"
        if ($mpl.ContainsKey($id)) {
            Copy-SourceNotice $license "$raw/LICENSE" $mpl[$id]
            if ($id -eq 'LibreHardwareMonitorLib') {
                Copy-SourceNotice $notices "$raw/THIRD-PARTY-NOTICES.txt" 'A60D5EE62F4D700CAFF38566F42874D554B8B530437C72804FB28B958CFBDA9B'
            } elseif ($id -eq 'DiskInfoToolkit') {
                Copy-SourceNotice $notices "$raw/THIRD-PARTY-NOTICES" '88BFE8BCF6132CCD09E4A99E96DF3D981346E9161DEF35577C28AA9AA4BBB1F9'
            }
        } elseif ($id -like 'System.*') {
            $license = 'dotnet-MIT.txt'
            Copy-SourceNotice $license "$raw/LICENSE.TXT" 'AE48DF11A335DC1A615F4F938B69CBA73BCF4485C4F97AF49B38EFB0F216353B'
            [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry('THIRD-PARTY-NOTICES.TXT'),"$out\$notices",$true)
        } elseif ($id -eq 'HidSharp') {
            $terms = 'Apache-2.0'
            $source = 'https://github.com/SeekHisKingdom/HIDSharp/tree/29e9ddd82700aacf0fd52aafab7db0aa9facfdf3'
            [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry('LICENSE.txt'),"$out\$license",$true)
        } elseif ($id -eq 'Mono.Posix.NETStandard') {
            # The NuGet project and license links point at the Mono project.
            # This version's nuspec does not identify a source commit.
            $terms = 'Mono project license'
            $source = 'https://github.com/mono/mono/tree/main/mcs/class/Mono.Posix'
            Copy-SourceNotice $license 'https://raw.githubusercontent.com/mono/mono/0f53e9e151d92944cacab3e24ac359410c606df6/LICENSE' '844242559DBDB96CB9CBE103B06C2BC8A349F19AD0B89D5C3CF830A8914333F6'
        } else { throw "No license mapping for $id" }

        "$id $version   $terms   ($license)"
        "$($meta.authors)   $($meta.copyright)"
        "https://www.nuget.org/packages/$id/$version"
        $source
        ''
    } finally { $zip.Dispose() }
}
@('AtmosTemps .NET dependencies', '',
  'Each package link is followed by its source repository.',
  'The MPL-2.0 libraries are distributed unmodified. Their corresponding source',
  'code is available at the linked commits under the Mozilla Public License 2.0.', '') + $index |
    Set-Content -LiteralPath "$out\NOTICE.txt" -Encoding utf8NoBOM
Write-Output "Staged notices for $($packages.Count) packages in $out"
