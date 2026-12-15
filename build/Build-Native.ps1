#Requires -Version 7.4
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$src=Join-Path $root 'src\Lakeside\Native'
Push-Location "$root\out\native"
try {
if(!('LakesideShaderCompiler' -as [type])){Add-Type -CompilerOptions '/unsafe' -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static unsafe class LakesideShaderCompiler {
 [DllImport("d3dcompiler_47.dll",ExactSpelling=true,CharSet=CharSet.Ansi)]
 [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
 static extern int D3DCompile(byte[] data,nuint len,string name,nint defs,nint inc,string entry,string profile,uint flags,uint effect,out nint ptr,out nint err);
 static byte[] Bytes(nint p) {
   void** vt=*(void***)p;
   var data=((delegate* unmanaged[Stdcall]<nint,nint>)vt[3])(p);
   var size=((delegate* unmanaged[Stdcall]<nint,nuint>)vt[4])(p);
   var bytes=new byte[size]; Marshal.Copy(data,bytes,0,(int)size);return bytes;
 }
 public static byte[] Shader(byte[] source, string entry, string target) {
    int hr=D3DCompile(source,(nuint)source.Length,null,0,0,entry,target,32768,0,out var p,out var err);
    try {
      if(hr<0)throw new Exception(err==0?"D3D compile failed":System.Text.Encoding.UTF8.GetString(Bytes(err)));
      return Bytes(p);
    } finally{ if(p!=0)Marshal.Release(p); if(err!=0)Marshal.Release(err); }
 }
}
"@}
    $code=[IO.File]::ReadAllBytes("$src\Scene.hlsl")
    $rotate=[IO.File]::ReadAllBytes("$src\Rotate.hlsl")
    $header=foreach($name in 'vertex','pixel','rotate'){
        $blob=switch($name){
            vertex {[LakesideShaderCompiler]::Shader($code,'vs','vs_5_0')}
            pixel  {[LakesideShaderCompiler]::Shader($code,'ps','ps_5_0')}
            rotate {[LakesideShaderCompiler]::Shader($rotate,'main','cs_5_0')}
        }
        "static const unsigned char $name[] = {"+($blob -join ',')+"};"
    }
    [IO.File]::WriteAllLines("$PWD\scene-shaders.h",[string[]]$header)
$zig='.\zig-x86_64-windows-0.14.1\zig.exe'
if(!(Test-Path $zig)){throw 'Run Fetch-RendererTools.ps1 first.'}
foreach($lib in 'd3d11','dxgi','kernel32','msvcrt'){
    if($lib -eq 'kernel32' -or $lib -eq 'msvcrt'){
        $apis=if($lib -eq 'kernel32'){'CloseHandle','CreateEventW','WaitForSingleObject'}else{'memcpy','memset'}
        [IO.File]::WriteAllLines("$PWD\$lib.def",(@("LIBRARY $lib.dll",'EXPORTS')+$apis))
        $def="$lib.def"
    }else{$def="zig-x86_64-windows-0.14.1\lib\libc\mingw\lib-common\$lib.def"}
    & $zig lld-link /lib "/def:$def" /machine:x64 "/out:$lib.lib"
    if($LASTEXITCODE){throw "Import library failed $lib"}
}
& $zig cc -target x86_64-windows-gnu -O3 -DNAPI_VERSION=8 -fno-stack-protector -ffreestanding '-Inode-v24.24.0/include/node' -I. -c "$src\Scene.c" -o ".\scene.obj"
if($LASTEXITCODE){throw 'Compute helper compile failed.'}
& $zig lld-link /nodefaultlib /noentry /dll /machine:x64 "/out:scene.node" "scene.obj" node.lib dxgi.lib d3d11.lib kernel32.lib msvcrt.lib
if($LASTEXITCODE){throw 'GPU link failed.'}
    if((Get-FileHash .\jpeg\bin\turbojpeg.dll).Hash -ne '3DD7A8A99DD744B4F53D8C8108CCA703ABE25C99CC526FC6BFC49CE681F975FD'){throw 'Unexpected JPEG DLL.'}
    & $zig cc -target x86_64-windows-gnu -O3 -DNAPI_VERSION=8 -fno-stack-protector -ffreestanding '-Inode-v24.24.0/include/node' -Ijpeg/include -c "$src\encoder.c" -o encoder.obj
    if($LASTEXITCODE){throw 'C compiler failed'}
    & $zig lld-link /nodefaultlib /noentry /dll /machine:x64 /out:encoder.node encoder.obj node.lib jpeg\lib\turbojpeg.lib
    if($LASTEXITCODE){throw 'Link failed'}
    Copy-Item -LiteralPath .\jpeg\bin\turbojpeg.dll -Destination .\turbojpeg.dll -Force
}finally{Pop-Location}
