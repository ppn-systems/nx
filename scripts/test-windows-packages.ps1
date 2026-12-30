# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
#
# After publish-windows.ps1 and pack-windows.ps1 for both architectures and pack-windows-msi.ps1, nx brand: every package
# holds, byte for byte, the installer that was handed to pack, the one that would have been signed.

param(
    [Parameter(Mandatory = $true)][string]$Version,
    [Parameter(Mandatory = $true)][string]$OutDir
)

. (Join-Path $PSScriptRoot 'windows-common.ps1')

$files = Join-Path $OutDir 'files'
foreach ($arch in 'x64', 'x86') {
    $handed = (Get-FileHash (Join-Path $OutDir "$arch\setup\Nx-Install.exe")).Hash
    $forMsi = Join-Path $OutDir "for-msi\Nx-$Version-windows-$arch-setup.exe"
    Assert-That ((Get-FileHash $forMsi).Hash -eq $handed) "$(Split-Path $forMsi -Leaf) is the file handed to pack"

    $unpacked = Join-Path $OutDir "unpacked-$arch"
    Expand-Archive (Join-Path $files "Nx-$Version-windows-$arch.zip") $unpacked -Force
    Assert-That ((Get-FileHash (Join-Path $unpacked 'Nx-Install.exe')).Hash -eq $handed) "the $arch zip holds the installer handed to pack"
    $machine = if ($arch -eq 'x64') { 0x8664 } else { 0x14c }
    Assert-That ((Get-Machine (Join-Path $unpacked 'Nx.exe')) -eq $machine) "the app in the $arch zip is an $arch program"
}

Assert-That (@(Get-ChildItem $files -Filter '*.exe').Count -eq 0) 'no program is among the files of a release'
Assert-That (@(Get-ChildItem $files -Filter '*.msi').Count -eq 1) 'one MSI is among the files of a release'

# The two installers as the MSI holds them, taken out of its cabinet: an administrative installation would write both
# to the one path they are placed at.
$held = Join-Path $OutDir 'msi'
$msi = Join-Path $files "Nx-$Version-windows.msi"
wix msi decompile $msi -x $held -o (Join-Path $held 'decompiled.wxs')
$streams = @(Get-ChildItem $held -Recurse -File | ForEach-Object { (Get-FileHash $_.FullName).Hash })
foreach ($arch in 'x64', 'x86') {
    $handed = (Get-FileHash (Join-Path $OutDir "$arch\setup\Nx-Install.exe")).Hash
    Assert-That (@($streams | Where-Object { $_ -eq $handed }).Count -eq 1) "the MSI holds the $arch installer handed to pack"
}
