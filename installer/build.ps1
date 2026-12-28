# Builds Holster and its installer into out\setup. Needs the .NET 10 SDK and Visual Studio's C++ build tools.
param([string]$Dotnet = 'dotnet')
$ErrorActionPreference = 'Stop'
$top = Split-Path $PSScriptRoot
$to = Join-Path $top 'out\setup'
$files = Join-Path $to 'files'
$version = ([xml](Get-Content (Join-Path $top 'Directory.Build.props'))).Project.PropertyGroup.Version
# The native build looks for Visual Studio with vswhere, which isn't on the PATH by itself.
$env:PATH += ";${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer"

if (Test-Path $files) { Remove-Item -Recurse $files }
# Without debug symbols: with them, the .exe has the path of the folder it was built in.
& $Dotnet publish (Join-Path $top 'src\Holster.App') -c Release -r win-x64 -p:NativeDebugSymbols=false -o $files
if ($LASTEXITCODE) { throw 'The build failed.' }

$tools = Join-Path $PSScriptRoot 'Tools.csproj'
& $Dotnet restore $tools
if ($LASTEXITCODE) { throw 'Inno Setup could not be fetched.' }
$packages = & $Dotnet msbuild $tools -getProperty:NuGetPackageRoot
$iscc = Join-Path $packages 'tools.innosetup\7.1.1\tools\ISCC.exe'
$signed = Get-AuthenticodeSignature $iscc
if ($signed.Status -ne 'Valid' -or $signed.SignerCertificate.Subject -notlike 'CN=Pyrsys B.V.,*') { throw "$iscc isn't signed by the makers of Inno Setup." }
& $iscc /Qp "/DVersion=$version" "/DFiles=$files" "/DOutput=$to" (Join-Path $PSScriptRoot 'Holster.iss')
if ($LASTEXITCODE) { throw 'The installer could not be made.' }
Get-FileHash (Join-Path $to "Holster-$version-setup.exe") | Select-Object Hash, Path | Format-List
