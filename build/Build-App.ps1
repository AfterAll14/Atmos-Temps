#Requires -Version 7.4
# Compile the tray with PowerShell's Roslyn compiler and the desktop runtime.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$out = Join-Path $root 'out\portable'
$shared = Join-Path $env:ProgramFiles 'dotnet\shared'
$core = Get-ChildItem "$shared\Microsoft.NETCore.App" -Directory |
    Where-Object { $_.Name -match '^10\.0\.\d+$' -and (Test-Path "$shared\Microsoft.WindowsDesktop.App\$($_.Name)") } |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
if (!$core) { throw 'The .NET 10 Desktop Runtime for Windows x64 is required.' }
$desktop = "$shared\Microsoft.WindowsDesktop.App\$($core.Name)"
foreach ($lib in 'Microsoft.CodeAnalysis','Microsoft.CodeAnalysis.CSharp') {
    Add-Type -LiteralPath "$PSHOME\$lib.dll"
}
$libs = @(
    Get-ChildItem $core.FullName -Filter '*.dll' -File | Where-Object {
        $_.Name -match '^(System\.|Microsoft\.Win32\.|mscorlib\.|netstandard\.)' -and $_.Name -notlike '*.Native.dll'
    } | ForEach-Object FullName
    "$($core.FullName)\Microsoft.CSharp.dll"
    foreach ($lib in 'System.Drawing.Common','System.Windows.Forms','System.Windows.Forms.Primitives',
        'System.Private.Windows.Core','System.Private.Windows.GdiPlus','Microsoft.Win32.SystemEvents','Accessibility') {
        "$desktop\$lib.dll"
    }
    "$out\LibreHardwareMonitorLib.dll"
    "$out\System.ServiceProcess.ServiceController.dll"
)
$refs = [Microsoft.CodeAnalysis.MetadataReference[]]@(
    foreach ($path in $libs) { [Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($path) }
)
$sources = @(
    foreach ($folder in 'App','Display','Sensors') {
        Get-ChildItem -LiteralPath "$root\src\$folder" -File -Filter '*.cs' | Sort-Object Name
    }
    Get-Item -LiteralPath "$root\src\Controls\ControlLink.cs"
)
$trees = [Microsoft.CodeAnalysis.SyntaxTree[]]@(
    foreach ($file in $sources) {
        [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText(
            [IO.File]::ReadAllText($file.FullName),$null,$file.Name)
    }
)
$options = [Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new([Microsoft.CodeAnalysis.OutputKind]::ConsoleApplication)
$options = $options.WithOptimizationLevel([Microsoft.CodeAnalysis.OptimizationLevel]::Release).WithAllowUnsafe($true)
$compile = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create('AtmosTemps',$trees,$refs,$options)
# Ship the same notice in the binary and as a plain file. A modified or missing
# sidecar must not change what a user acknowledges on first launch.
$notices = [Microsoft.CodeAnalysis.ResourceDescription[]]@(
    foreach ($name in 'LICENSE.txt','DISCLAIMER.txt') {
        $path = Join-Path $root $name
        $open = [Func[IO.Stream]]{ [IO.File]::OpenRead($path) }.GetNewClosure()
        [Microsoft.CodeAnalysis.ResourceDescription]::new($name,$open,$false)
    }
)
$stream = [IO.MemoryStream]::new()
try {
    $result = $compile.Emit($stream,$null,$null,$null,$notices)
    foreach ($d in $result.Diagnostics) { if ($d.Severity -in 'Warning','Error') { $d.ToString() } }
    if (!$result.Success) { throw 'Atmos Temps compilation failed.' }
    [IO.File]::WriteAllBytes("$out\AtmosTemps.dll",$stream.ToArray())
} finally { $stream.Dispose() }
@{runtimeOptions=@{tfm='net10.0';framework=@{name='Microsoft.WindowsDesktop.App';version='10.0.0'}}} |
    ConvertTo-Json -Depth 4 | Set-Content -LiteralPath "$out\AtmosTemps.runtimeconfig.json" -Encoding utf8NoBOM
Write-Output "$out\AtmosTemps.dll"
