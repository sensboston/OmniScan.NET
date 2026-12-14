# Builds the Microsoft Store package: store\out\OmniScan.NET_<version>_x64.msix.
# The Store signs the package itself; to try it here, register the unpacked layout instead
# (Settings > For developers > Developer Mode):  Add-AppxPackage -Register store\out\layout\AppxManifest.xml
# Needs the Windows SDK (makeappx, makepri).
param([string]$Configuration = 'Release')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $PSScriptRoot 'out'
$layout = Join-Path $out 'layout'

[xml]$props = Get-Content (Join-Path $root 'Directory.Build.props')
$version = ($props.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version + '.0'

$sdk = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64\makeappx.exe" |
    Sort-Object { [version]$_.Directory.Parent.Name } | Select-Object -Last 1
if (-not $sdk) { throw 'Windows SDK not found (makeappx.exe).' }
$makeappx = $sdk.FullName
$makepri = Join-Path $sdk.DirectoryName 'makepri.exe'

Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $layout | Out-Null

# The full program with the .NET runtime inside, built for the Store.
dotnet publish (Join-Path $root 'src\OmniScan.Net.App') -c $Configuration -r win-x64 -p:Store=true -o (Join-Path $out 'publish')
if ($LASTEXITCODE) { throw 'dotnet publish failed.' }
Copy-Item (Join-Path $out 'publish\OmniScan.exe') $layout
Copy-Item (Join-Path $PSScriptRoot 'Assets') $layout -Recurse
(Get-Content (Join-Path $PSScriptRoot 'Package.appxmanifest') -Raw).Replace('$VERSION$', $version) |
    Set-Content (Join-Path $layout 'AppxManifest.xml') -Encoding utf8NoBOM

# resources.pri: lets Windows pick the image of the right size for each place.
$priConfig = Join-Path $out 'priconfig.xml'
& $makepri createconfig /cf $priConfig /dq en-US /pv 10.0.0 /o | Out-Null
& $makepri new /pr $layout /cf $priConfig /mn (Join-Path $layout 'AppxManifest.xml') /of (Join-Path $layout 'resources.pri') /o | Out-Null
if ($LASTEXITCODE) { throw 'makepri failed.' }

$package = Join-Path $out "OmniScan.NET_${version}_x64.msix"
& $makeappx pack /d $layout /p $package /o | Out-Null
if ($LASTEXITCODE) { throw 'makeappx failed.' }
Write-Host "Package: $package"
