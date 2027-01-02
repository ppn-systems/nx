# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
#
# Phase 1 of the single-shell Windows release flow (packages.yml): publishes the unbranded desktop shell (Nx.Desktop)
# ONCE per architecture (x64 Native AOT, x86 CoreCLR) into <OutDir>\<Arch>\app and verifies its Windows API floor.
# Every brand then stamps its own metadata, icons and VersionInfo onto a copy of this shell (prepare-windows-brand.ps1).

param(
    [Parameter(Mandatory = $true)][ValidateSet('x64', 'x86')][string]$Arch,
    [Parameter(Mandatory = $true)][string]$Version,
    [Parameter(Mandatory = $true)][string]$OutDir
)

. (Join-Path $PSScriptRoot 'windows-common.ps1')

$app = Join-Path $OutDir "$Arch\app"
if (Test-Path $app) { Remove-Item $app -Recurse -Force }

dotnet publish (Join-Path $repoRoot 'app\Nx.Desktop\Nx.Desktop.csproj') -c Release -r "win-$Arch" -o $app "-p:Version=$Version"
Remove-Item "$app\*" -Include *.pdb, *.xml -Recurse

$imports = Join-Path $PSScriptRoot 'check-windows-imports.cs'
dotnet run $imports -- --arch $Arch $app
if ($Arch -eq 'x86') {
    # The check's proof of itself: against Windows 7 it has something to say.
    dotnet run $imports -- --arch $Arch --floor 6.1 --expect WaitOnAddress --expect SetDefaultDllDirectories $app
}

Get-ChildItem $app -File -Recurse | Measure-Object Length -Sum | ForEach-Object {
    Write-Host ('Shell {0}: {1} files, {2:N0} MB' -f $Arch, $_.Count, ($_.Sum / 1MB))
}
