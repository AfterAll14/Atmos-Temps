#Requires -Version 7.4
# Offline x64 build. Panel.xaml is loaded at runtime, so keep it as plain XAML.
$ErrorActionPreference = 'Stop'
if (-not [Environment]::Is64BitProcess) { throw 'Run in 64-bit PowerShell 7.' }
$root = Split-Path $PSScriptRoot
$src = Join-Path $root 'src\Controls'
$name = 'Lakeside Controls'
$out = Join-Path $root 'out\renderer\Lakeside'
$shared = Join-Path $env:ProgramFiles 'dotnet\shared'
$desktop = Get-ChildItem -LiteralPath "$shared\Microsoft.WindowsDesktop.App" -Directory |
    Where-Object Name -Match '^10\.0\.\d+$' | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
if (!$desktop) { throw 'Missing x64 .NET 10 Windows Desktop runtime.' }
$core = Join-Path $shared "Microsoft.NETCore.App\$($desktop.Name)"
foreach ($lib in 'Microsoft.CodeAnalysis','Microsoft.CodeAnalysis.CSharp') {
    Add-Type -LiteralPath (Join-Path $PSHOME "$lib.dll")
}
$refs = [Microsoft.CodeAnalysis.MetadataReference[]] @(
    foreach ($file in Get-ChildItem -LiteralPath $core -Filter '*.dll' -File) {
        if ($file.Name -match '^(System\.|Microsoft\.Win32\.|mscorlib\.|netstandard\.)' -and
            $file.Name -notlike '*.Native.dll') {
            [Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($file.FullName)
        }
    }
    foreach ($lib in 'WindowsBase','PresentationCore','PresentationFramework','System.Xaml',
                     'System.IO.Packaging','System.Windows.Extensions','System.Windows.Controls.Ribbon',
                     'System.Windows.Input.Manipulations','UIAutomationTypes','UIAutomationProvider',
                     'System.Configuration.ConfigurationManager','Microsoft.Win32.SystemEvents') {
        [Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile((Join-Path $desktop.FullName "$lib.dll"))
    }
)
$trees = [Microsoft.CodeAnalysis.SyntaxTree[]] @(
    foreach ($file in 'Panel.cs','ControlLink.cs') {
        [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText(
            [IO.File]::ReadAllText((Join-Path $src $file)), $null, $file)
    }
)
$assets = [ordered]@{'Panel.xaml'="$src\Panel.xaml"; 'App.ico'="$root\assets\AtmosTemps.ico"}
$resources = [Microsoft.CodeAnalysis.ResourceDescription[]] @(
    foreach ($asset in $assets.GetEnumerator()) {
        $file = Get-Item -LiteralPath $asset.Value
        $open = [IO.FileInfo].GetMethod('OpenRead').CreateDelegate([Func[IO.Stream]],$file)
        [Microsoft.CodeAnalysis.ResourceDescription]::new($asset.Key,$open,$true)
    }
)
$options = [Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new(
    [Microsoft.CodeAnalysis.OutputKind]::WindowsApplication)
$options = $options.WithOptimizationLevel([Microsoft.CodeAnalysis.OptimizationLevel]::Release)
$compile = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create($name,$trees,$refs,$options)
$stream = [IO.MemoryStream]::new()
try {
    $result = $compile.Emit($stream,$null,$null,$null,$resources)
    foreach ($d in $result.Diagnostics) {
        if ($d.Severity -in 'Warning','Error') { Write-Output $d.ToString() }
    }
    if (!$result.Success) { throw 'Controller compilation failed.' }
    $assembly = $stream.ToArray()
} finally { $stream.Dispose() }

# Same pinned, unmodified Microsoft SDK template as the tray application.
$package = [IO.File]::ReadAllBytes("$root\out\nuget\microsoft.netcore.app.host.win-x64.10.0.14.nupkg")
$expected = 'Kn602fS/n6hsgpCW8HzykOu31D/oNrxhETNlgoou5yj7Zvvw9KWX3GnG7hevtm9R3VKdP1kPEfQ0Y3eo83YafQ=='
if ([Convert]::ToBase64String([Security.Cryptography.SHA512]::HashData($package)) -cne $expected) {
    throw 'Apphost package does not match the pinned NuGet SHA-512.'
}
$archive = [IO.Compression.ZipArchive]::new([IO.MemoryStream]::new($package))
$template = [IO.MemoryStream]::new()
try {
    $entry = $archive.GetEntry('runtimes/win-x64/native/apphost.exe').Open()
    try { $entry.CopyTo($template) } finally { $entry.Dispose() }
    $image = $template.ToArray()
    $template.Position = 0
    $reader = [Reflection.PortableExecutable.PEReader]::new($template)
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
$marker = 'c3ab8ff13720e8ad9047dd39466b3c8974e592c2fa383d4a3960714caef0c4f2'
$text = [Text.Encoding]::ASCII.GetString($image)
$position = $text.IndexOf($marker, [StringComparison]::Ordinal)
if ($position -lt 0 -or $position -ne $text.LastIndexOf($marker, [StringComparison]::Ordinal)) {
    throw 'Missing or ambiguous apphost path placeholder.'
}
[Array]::Clear($image,$position,$marker.Length)
[Text.Encoding]::UTF8.GetBytes("$name.dll").CopyTo($image,$position)
[BitConverter]::GetBytes([uint16]2).CopyTo($image,$subsystem)
[void][IO.Directory]::CreateDirectory($out)
[IO.File]::WriteAllBytes("$out\$name.dll",$assembly)
@{runtimeOptions=@{tfm='net10.0';framework=@{name='Microsoft.WindowsDesktop.App';version='10.0.0'}}} |
    ConvertTo-Json -Depth 4 | Set-Content -LiteralPath "$out\$name.runtimeconfig.json" -Encoding utf8NoBOM
[IO.File]::WriteAllBytes("$out\$name.exe",$image)
Write-Output "$out\$name.exe"
