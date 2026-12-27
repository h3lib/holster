# Builds loader.c into src\Holster.Core\Loader\libmain.so, which is part of Holster. Needed only after changing it.
param([string]$Ndk = $env:ANDROID_NDK_HOME)
$ErrorActionPreference = 'Stop'
if (-not $Ndk) { throw 'Give the folder of the Android NDK with -Ndk, or in ANDROID_NDK_HOME.' }
$clang = Join-Path $Ndk 'toolchains\llvm\prebuilt\windows-x86_64\bin\clang.exe'
$to = Join-Path $PSScriptRoot '..\src\Holster.Core\Loader'
New-Item -ItemType Directory -Force $to | Out-Null
& $clang --target=aarch64-linux-android29 -shared -fPIC -Os -std=c17 -Wall -Wextra -Werror -fvisibility=hidden -s `
    '-Wl,-soname,libmain.so' '-Wl,-z,max-page-size=16384' '-Wl,--build-id=none' '-Wl,--no-undefined' `
    -o (Join-Path $to 'libmain.so') (Join-Path $PSScriptRoot 'loader.c') -llog -ldl
if ($LASTEXITCODE) { throw 'The build failed.' }
Get-Item (Join-Path $to 'libmain.so') | Select-Object Name, Length
