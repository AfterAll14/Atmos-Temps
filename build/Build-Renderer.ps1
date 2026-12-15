#Requires -Version 7.4
# Build the standalone LCD renderer from source with pinned Windows x64 tools.
$ErrorActionPreference='Stop'
if(!$IsWindows -or ![Environment]::Is64BitProcess){throw 'Use x64 PowerShell 7 on Windows.'}
$root = Split-Path $PSScriptRoot
$src = "$root\src\Lakeside"
$cache = "$root\out\native"
$out = "$root\out\renderer\Lakeside"
$packageDir = "$root\out\nuget"
$package = 'microsoft.netcore.app.host.win-x64.10.0.14.nupkg'

& "$PSScriptRoot\Fetch-RendererTools.ps1" | Out-Null
& "$PSScriptRoot\Build-Native.ps1"
& "$PSScriptRoot\Build-Controls.ps1"

& tar.exe -xf "$cache\canvas.tgz" -C $cache package/index.js package/geometry.js package/load-image.js package/LICENSE
if ($LASTEXITCODE) { throw 'Cannot unpack canvas.' }
& tar.exe -xf "$cache\canvas-win32-x64-msvc.tgz" -C $cache package/skia.win32-x64-msvc.node
if ($LASTEXITCODE) { throw 'Cannot unpack the canvas backend.' }

foreach ($dir in "$out\Sim","$out\canvas","$out\Licenses") { [void][IO.Directory]::CreateDirectory($dir) }
Copy-Item -LiteralPath "$cache\node-v24.24.0.exe" -Destination "$out\node.exe" -Force
foreach ($file in 'index.js','geometry.js','load-image.js','skia.win32-x64-msvc.node') {
    Copy-Item -LiteralPath "$cache\package\$file" -Destination "$out\canvas" -Force
}
[IO.File]::WriteAllText("$out\canvas\js-binding.js","module.exports = require('./skia.win32-x64-msvc.node');")
Copy-Item -LiteralPath "$cache\package\LICENSE" -Destination "$out\Licenses\Canvas.txt" -Force
Copy-Item -LiteralPath "$cache\Node-LICENSE.txt","$cache\jpeg\doc\LICENSE.md","$cache\jpeg\doc\README.ijg" -Destination "$out\Licenses" -Force
& tar.exe -xf "$packageDir\$package" -C $packageDir LICENSE.TXT THIRD-PARTY-NOTICES.TXT
if ($LASTEXITCODE) { throw 'Cannot unpack .NET apphost notices.' }
foreach ($file in 'LICENSE.TXT','THIRD-PARTY-NOTICES.TXT') {
    Copy-Item -LiteralPath "$packageDir\$file" -Destination "$out\Licenses\AppHost-$file" -Force
}
[IO.File]::WriteAllText("$out\Licenses\NOTICE.txt","This software is based in part on the work of the Independent JPEG Group. Uses libjpeg-turbo 3.2.1.")
foreach ($file in 'houses','lake','game','residents','emergency') {
    Copy-Item -LiteralPath "$src\Sim\$file.js" -Destination "$out\Sim" -Force
}
# Generate the unbranded HUD for the name layer and the temperature atlas.
$refs='System.Drawing.Common','System.Drawing.Primitives','System.Runtime','System.Collections','System.Linq','System','System.Drawing','System.Private.Windows.Core','System.Private.Windows.GdiPlus'
Add-Type -LiteralPath "$src\PanelArt.cs" -ReferencedAssemblies $refs -CompilerOptions '/optimize'
[PanelArt]::Labels("$out\Sim\glass.png")
[PanelArt]::Atlas("$out\Sim\digits.png")
Copy-Item -LiteralPath "$cache\encoder.node","$cache\scene.node","$cache\turbojpeg.dll" -Destination $out -Force
Copy-Item -LiteralPath "$src\render.cjs","$src\native.cjs","$src\vector.cjs","$src\scene-fast.cjs" -Destination $out -Force

# Render a frame without opening USB or requiring a particular GPU.
Push-Location $out
try {
    & .\node.exe --no-global-search-paths -e @"
require('./scene.node');
require('./native.cjs')(120,performance,0).then(frame => {
  const jpeg = frame(45,50,0,Buffer.alloc(12),0);
  if (jpeg.readUInt16BE(0) !== 0xffd8 || jpeg.readUInt16BE(jpeg.length-2) !== 0xffd9)
    throw Error('Invalid village JPEG');
});
"@
    if ($LASTEXITCODE) { throw 'Village renderer self-test failed.' }
} finally { Pop-Location }
Write-Output "Built and tested $out"
