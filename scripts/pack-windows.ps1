# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
#
# Phase 2 of the Windows files, after publish-windows.ps1 and after signing: copies what phase 1 left into the files of
# a release, in <OutDir>\files. It builds nothing of the app or the installer, so what was signed is what is released.
#
#   x64   <Name>-<version>-windows-x64.zip, <Name>-<version>-Install.exe, <Name>-<version>-windows-x64.msi
#   x86   <Name>-<version>-windows-x86.zip
#
# The x86 installer is never a file of a release: by itself it would run a kernel32.dll laid beside it (issue #948). It
# is handed to the MSI in <OutDir>\for-msi\<Name>-<version>-windows-x86-setup.exe, which no release takes.
#
# The MSI is signed after this. Needs WiX 5 for x64.

param(
    [Parameter(Mandatory = $true)][ValidateSet('x64', 'x86')][string]$Arch,
    [Parameter(Mandatory = $true)][string]$Version,
    [Parameter(Mandatory = $true)][string]$OutDir,
    [string]$Brand = 'nx'
)

. (Join-Path $PSScriptRoot 'windows-common.ps1')

$name = Get-BrandName $Brand
$app = Join-Path $OutDir "$Arch\app"
$installer = Join-Path $OutDir "$Arch\setup\$name-Install.exe"
$files = Join-Path $OutDir 'files'
$null = New-Item -ItemType Directory -Path $files -Force

Copy-Item $installer (Join-Path $app "$name-Install.exe") -Force
if ($Arch -eq 'x64') {
    Copy-Item $installer (Join-Path $files "$name-$Version-Install.exe") -Force
} else {
    $forMsi = Join-Path $OutDir 'for-msi'
    $null = New-Item -ItemType Directory -Path $forMsi -Force
    Copy-Item $installer (Join-Path $forMsi "$name-$Version-windows-x86-setup.exe") -Force
}
Compress-Archive "$app\*" (Join-Path $files "$name-$Version-windows-$Arch.zip") -Force
if ($Arch -eq 'x64') {
    pwsh (Join-Path $PSScriptRoot 'build-windows-msi.ps1') -Brand $Brand -Version $Version -InstallerExe $installer `
        -OutputMsi (Join-Path $files "$name-$Version-windows-x64.msi")
}
