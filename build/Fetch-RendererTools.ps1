#Requires -Version 7.4
# Bootstrap build-only tools locally. Verify archive hashes before extraction.
# No machine install. The official JPEG installer is only opened as an archive.
$ErrorActionPreference='Stop'
$cache = Join-Path $PSScriptRoot '..\out\native'
[void][IO.Directory]::CreateDirectory($cache)
Push-Location $cache
try {
    function Get-LakesideArchive([string]$url,[string]$file,[string]$hash) {
        if(!(Test-Path -LiteralPath $file)){
            & curl.exe -fsSL --retry 2 --proto '=https' --proto-redir '=https' -o "$file.part" $url
            if($LASTEXITCODE){throw "Failed to download $file"}
            Move-Item -LiteralPath "$file.part" -Destination $file -Force
        }
        $algorithm=if($hash.Length -eq 128){'SHA512'}else{'SHA256'}
        if((Get-FileHash -LiteralPath $file -Algorithm $algorithm).Hash -ne $hash){throw "Bad checksum for $file"}
    }
    Get-LakesideArchive 'https://ziglang.org/download/0.14.1/zig-x86_64-windows-0.14.1.zip' 'zig.zip' '554f5378228923ffd558eac35e21af020c73789d87afeabf4bfd16f2e6feed2c'
    Get-LakesideArchive 'https://nodejs.org/dist/v24.24.0/win-x64/node.lib' 'node.lib' 'a0a84aa03917b578d286010b7521837e9ff1136ffb2e4a406c14316c33fd06f7'
    Get-LakesideArchive 'https://nodejs.org/dist/v24.24.0/node-v24.24.0-headers.tar.gz' 'node-headers.tar.gz' '5e9405ddbc35b4272cea7c6a45065eb446d88793dc0a4ff8756a91af82c472a5'
    Get-LakesideArchive 'https://raw.githubusercontent.com/nodejs/node/v24.24.0/LICENSE' 'Node-LICENSE.txt' '0D3371E921EA91519C5FB046F169EB2FB3AC3A9CEE53D06A7E87604425DC491B'
    Get-LakesideArchive 'https://registry.npmjs.org/7zip-bin/-/7zip-bin-5.2.0.tgz' '7zip.tgz' 'BA44CF561A86E2337332BA36A80F4748249254937768DEED95BFA17EA602B77111D325ABA1E036551DFC30DACE1CB43F7158FE0DA20C69DD24142B565A8C21FC'
    Get-LakesideArchive 'https://github.com/ip7z/7zip/releases/download/26.06/7z2606-x64.exe' 'full.exe' '9b697f65ecc2d9b0152f5ee96d72dde522a7827690349d9307935dacf40f42ec'
    Get-LakesideArchive 'https://github.com/libjpeg-turbo/libjpeg-turbo/releases/download/3.2.1/libjpeg-turbo-3.2.1-vc-x64.exe' 'jpeg.exe' '1f05bc3ed1585e6b12a8b0c24c8c5f07b1f6d90d01b4b709b331bedc9d6e5838'
    Get-LakesideArchive 'https://nodejs.org/dist/v24.24.0/win-x64/node.exe' 'node-v24.24.0.exe' '48D1892809AC34D21AED7B21B3FBF6D6A4273B34A6637215E02F2D8FCEFCB38E'
    Get-LakesideArchive 'https://registry.npmjs.org/@napi-rs/canvas/-/canvas-0.1.100.tgz' 'canvas.tgz' 'EC7DC504D4ADE7FD36846D16643E50EED5C914335F3A86B6A2A8D632391E5BFA'
    Get-LakesideArchive 'https://registry.npmjs.org/@napi-rs/canvas-win32-x64-msvc/-/canvas-win32-x64-msvc-0.1.100.tgz' 'canvas-win32-x64-msvc.tgz' 'A918366995D85D6989BD85C1C82F21EAE90479CB1DF40C2D6867CCB00338595B'
    foreach($archive in 'zig.zip','node-headers.tar.gz'){
        & tar.exe -xf $archive
        if($LASTEXITCODE){throw "Could not extract $archive"}
    }
    & tar.exe -xf 7zip.tgz package/win/x64/7za.exe
    if($LASTEXITCODE){throw 'Could not extract the archive tool.'}
    & .\package\win\x64\7za.exe x full.exe -ofull -y 7z.exe 7z.dll
    if($LASTEXITCODE){throw 'Could not extract 7-Zip.'}
    & .\full\7z.exe x jpeg.exe -ojpeg -y 'bin\turbojpeg.dll' 'include\turbojpeg.h' 'lib\turbojpeg.lib' 'doc\LICENSE.md' 'doc\README.ijg'
    if($LASTEXITCODE){throw 'Could not extract the JPEG SDK.'}
}finally{Pop-Location}
