# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
#
# Phase 3 of the Windows files, once, after pack-windows.ps1 ran for x64 and for x86: the MSI of a release, the one
# Windows file a person downloads, built from the two signed installers that pack left in <OutDir>\for-msi.
#
#   <OutDir>\files\<Name>-<version>-windows.msi
#
# The MSI is signed after this. Needs WiX 5.

param(
    [Parameter(Mandatory = $true)][string]$Version,
    [Parameter(Mandatory = $true)][string]$OutDir,
    [string]$Brand = 'nx'
)

. (Join-Path $PSScriptRoot 'windows-common.ps1')

$name = Get-BrandName $Brand
$forMsi = Join-Path $OutDir 'for-msi'
pwsh (Join-Path $PSScriptRoot 'build-windows-msi.ps1') -Brand $Brand -Version $Version `
    -InstallerX64 (Join-Path $forMsi "$name-$Version-windows-x64-setup.exe") `
    -InstallerX86 (Join-Path $forMsi "$name-$Version-windows-x86-setup.exe") `
    -OutputMsi (Join-Path $OutDir "files\$name-$Version-windows.msi")
# Said here too, so that a caller that reads exit codes and not exceptions does not go on without an MSI.
if ($LASTEXITCODE -ne 0) { throw "The MSI did not build: build-windows-msi.ps1 ended with $LASTEXITCODE" }
