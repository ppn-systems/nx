# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
#
# Phase 2 of the single-shell Windows release flow (packages.yml): produces one brand's Windows app and installer for
# one architecture by stamping the pre-built desktop shell (brand-windows.ps1) and publishing the tiny Nx.Install
# executable for that brand, then verifies Windows API imports and confirms the branded executable starts.
# Signing comes right after, followed by pack-windows.ps1 and pack-windows-msi.ps1.

param(
    [Parameter(Mandatory = $true)][ValidateSet('x64', 'x86')][string]$Arch,
    [Parameter(Mandatory = $true)][string]$Version,
    [Parameter(Mandatory = $true)][string]$ShellDir,
    [Parameter(Mandatory = $true)][string]$OutDir,
    [string]$Brand = 'nx'
)

. (Join-Path $PSScriptRoot 'windows-common.ps1')

$name = Get-BrandName $Brand
$brandArguments = @()
if ($name -ne 'Nx') { $brandArguments += "-p:Brand=$Brand" }

$shellApp = Join-Path $ShellDir "$Arch\app"
if (-not (Test-Path (Join-Path $shellApp 'Nx.exe'))) {
    throw "Pre-built desktop shell not found at $shellApp\Nx.exe"
}

$app = Join-Path $OutDir "$Arch\app"
$setup = Join-Path $OutDir "$Arch\setup"
if (Test-Path $app) { Remove-Item $app -Recurse -Force }
if (Test-Path $setup) { Remove-Item $setup -Recurse -Force }
$null = New-Item -ItemType Directory -Path $app -Force
Copy-Item -Path "$shellApp\*" -Destination $app -Recurse -Force

# Stamp the brand metadata, logos, Win32 icon and VersionInfo onto the shell executable.
$sourceExe = Join-Path $app 'Nx.exe'
$brandedExe = Join-Path $app "$name.exe"
& (Join-Path $PSScriptRoot 'brand-windows.ps1') -ExePath $sourceExe -OutputExePath $brandedExe -Brand $Brand -Version $Version
if ($name -ne 'Nx' -and (Test-Path $sourceExe)) {
    Remove-Item -Path $sourceExe -Force
}

# Nx.Install has no Avalonia/Nalix dependencies (~16s) and on x86 is PublishSingleFile=true, so publish it per brand.
dotnet publish (Join-Path $repoRoot 'installer\Nx.Install\Nx.Install.csproj') -c Release -r "win-$Arch" -o $setup "-p:Version=$Version" @brandArguments
Remove-Item "$setup\*" -Include *.pdb, *.xml -Recurse

$imports = Join-Path $PSScriptRoot 'check-windows-imports.cs'
dotnet run $imports -- --arch $Arch $app $setup
if ($Arch -eq 'x86') {
    dotnet run $imports -- --arch $Arch --floor 6.1 --expect WaitOnAddress --expect SetDefaultDllDirectories $app $setup
}

# Confirm the branded executable launches cleanly and opens a window in its expected bitness.
$wow64 = $Arch -eq 'x86'
Test-AppStart $brandedExe $wow64

Assert-That (Test-Path (Join-Path $setup "$name-Install.exe")) "the $Arch installer is one file to sign and pack"
Get-ChildItem $app, $setup -File -Recurse | Measure-Object Length -Sum | ForEach-Object {
    Write-Host ('{0} {1}: {2} files, {3:N0} MB' -f $name, $Arch, $_.Count, ($_.Sum / 1MB))
}
