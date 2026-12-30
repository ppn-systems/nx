# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
#
# After publish-windows.ps1 and pack-windows.ps1 for both architectures, nx brand: every package holds, byte for byte,
# the installer that was handed to pack, the one that would have been signed.

param(
    [Parameter(Mandatory = $true)][string]$Version,
    [Parameter(Mandatory = $true)][string]$OutDir
)

. (Join-Path $PSScriptRoot 'windows-common.ps1')

$files = Join-Path $OutDir 'files'
foreach ($arch in 'x64', 'x86') {
    $handed = (Get-FileHash (Join-Path $OutDir "$arch\setup\Nx-Install.exe")).Hash
    $standalone = if ($arch -eq 'x64') { Join-Path $files "Nx-$Version-Install.exe" } else { Join-Path $OutDir "for-msi\Nx-$Version-windows-x86-setup.exe" }
    Assert-That ((Get-FileHash $standalone).Hash -eq $handed) "$(Split-Path $standalone -Leaf) is the file handed to pack"

    $unpacked = Join-Path $OutDir "unpacked-$arch"
    Expand-Archive (Join-Path $files "Nx-$Version-windows-$arch.zip") $unpacked -Force
    Assert-That ((Get-FileHash (Join-Path $unpacked 'Nx-Install.exe')).Hash -eq $handed) "the $arch zip holds the installer handed to pack"
    $machine = if ($arch -eq 'x64') { 0x8664 } else { 0x14c }
    Assert-That ((Get-Machine (Join-Path $unpacked 'Nx.exe')) -eq $machine) "the app in the $arch zip is an $arch program"
}

Assert-That (@(Get-ChildItem $files -Filter '*x86*' | Where-Object { $_.Extension -ne '.zip' }).Count -eq 0) `
    'no x86 installer is among the files of a release'

# An administrative installation unpacks what the MSI places, without installing anything.
$placed = Join-Path $OutDir 'msi'
$msi = Join-Path $files "Nx-$Version-windows-x64.msi"
$process = Start-Process msiexec.exe -ArgumentList '/a', "`"$msi`"", '/qn', "TARGETDIR=`"$placed`"" -Wait -PassThru
Assert-That ($process.ExitCode -eq 0) "the MSI unpacks, msiexec ended with $($process.ExitCode)"
$inMsi = @(Get-ChildItem $placed -Recurse -Filter 'Nx-Install.exe')
Assert-That ($inMsi.Count -eq 1) 'the MSI places one installer'
Assert-That ((Get-FileHash $inMsi[0].FullName).Hash -eq (Get-FileHash (Join-Path $OutDir 'x64\setup\Nx-Install.exe')).Hash) `
    'the MSI places the installer handed to pack'
