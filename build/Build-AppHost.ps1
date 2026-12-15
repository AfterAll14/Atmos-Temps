#Requires -Version 7.4
# Create a framework-dependent Windows x64 apphost using Microsoft's SDK template.
# See dotnet/runtime v10.0.14 src/installer/managed/Microsoft.NET.HostModel/AppHost/HostWriter.cs
$ErrorActionPreference = 'Stop'
$out = Join-Path (Split-Path $PSScriptRoot) 'out\nuget'
[void][IO.Directory]::CreateDirectory($out)
$name = 'microsoft.netcore.app.host.win-x64'
$version = '10.0.14'
$file = "$name.$version.nupkg"
$cache = Join-Path $out $file
# https://api.nuget.org/v3/catalog0/data/2026.10.25.17.30.18/microsoft.netcore.app.host.win-x64.10.0.14.json
$expected = 'Kn602fS/n6hsgpCW8HzykOu31D/oNrxhETNlgoou5yj7Zvvw9KWX3GnG7hevtm9R3VKdP1kPEfQ0Y3eo83YafQ=='
if (!(Test-Path -LiteralPath $cache)) {
    Invoke-WebRequest "https://api.nuget.org/v3-flatcontainer/$name/$version/$file" -OutFile $cache -TimeoutSec 60
}
$package = [IO.File]::ReadAllBytes($cache)
if ([Convert]::ToBase64String([Security.Cryptography.SHA512]::HashData($package)) -cne $expected) {
    throw 'Apphost package does not match the pinned NuGet SHA-512.'
}
$archive = [IO.Compression.ZipArchive]::new([IO.MemoryStream]::new($package))
$template = [IO.MemoryStream]::new()
try {
    $archive.GetEntry('runtimes/win-x64/native/apphost.exe').Open().CopyTo($template)
    $image = $template.ToArray()
    $template.Position = 0
    $reader = [System.Reflection.PortableExecutable.PEReader]::new($template)
    try {
        $h = $reader.PEHeaders
        if ($h.CoffHeader.Machine -ne 'Amd64' -or $h.PEHeader.Subsystem -ne 'WindowsCui' -or
            $h.PEHeader.CertificateTableDirectory.Size -ne 0) { throw 'Unexpected apphost template.' }
        $subsystem = $h.PEHeaderStartOffset + 68
    } finally { $reader.Dispose() }
} finally {
    $archive.Dispose()
    $template.Dispose()
}

# Fill the app binary path reserved by the .NET SDK and select Windows GUI.
$marker = 'c3ab8ff13720e8ad9047dd39466b3c8974e592c2fa383d4a3960714caef0c4f2'
$text = [Text.Encoding]::ASCII.GetString($image)
$position = $text.IndexOf($marker, [StringComparison]::Ordinal)
if ($position -lt 0 -or $position -ne $text.LastIndexOf($marker, [StringComparison]::Ordinal)) {
    throw 'Missing or ambiguous apphost path placeholder.'
}
[Array]::Clear($image, $position, $marker.Length)
$target = 'AtmosTemps.dll'
[Text.Encoding]::UTF8.GetBytes($target).CopyTo($image, $position)
[BitConverter]::GetBytes([uint16]2).CopyTo($image, $subsystem)
if (!('AtmosAppHostIcon' -as [type])) { Add-Type -LiteralPath "$PSScriptRoot\AppHostIcon.cs" }
$portable = [IO.Path]::GetFullPath("$PSScriptRoot\..\out\portable")
[void][IO.Directory]::CreateDirectory($portable)
$destination = Join-Path $portable 'AtmosTemps.exe'
$staged = Join-Path $portable ([IO.Path]::GetRandomFileName())
try {
    [IO.File]::WriteAllBytes($staged, $image)
    $release = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $portable $target)).Version
    [AtmosAppHostIcon]::Embed($staged, "$PSScriptRoot\..\assets\AtmosTemps.ico", $release)
    $info = [Diagnostics.FileVersionInfo]::GetVersionInfo($staged)
    if ($info.FileDescription -cne 'Atmos Temps' -or $info.ProductName -cne 'Atmos Temps' -or
        $info.FileVersionRaw -ne $release -or $info.ProductVersionRaw -ne $release) {
        throw 'The Windows apphost is missing the expected product metadata.'
    }
    [IO.File]::Move($staged, $destination, $true)
} finally { [IO.File]::Delete($staged) }
Write-Output $destination
