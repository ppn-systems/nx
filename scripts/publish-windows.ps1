# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
#
# Phase 1 of the Windows files, for packages.yml and for CI: publishes the app and the installer of one brand for one
# architecture and checks what was published. Signing comes after it, then pack-windows.ps1.
#
#   <OutDir>\<Arch>\app     the app's folder
#   <OutDir>\<Arch>\setup   <Name>-Install.exe
#
# x64 is Native AOT, x86 runs on CoreCLR (app\Nx.Desktop\Windows.x86.targets). The checks need a 64-bit Windows with a
# desktop.

param(
    [Parameter(Mandatory = $true)][ValidateSet('x64', 'x86')][string]$Arch,
    [Parameter(Mandatory = $true)][string]$Version,
    [Parameter(Mandatory = $true)][string]$OutDir,
    [string]$Brand = 'nx',
    # Where to keep pictures of the running app; with it the app is also started on its sample data.
    [string]$Pictures = ''
)

. (Join-Path $PSScriptRoot 'windows-common.ps1')

$name = Get-BrandName $Brand
$brandArguments = @()
if ($name -ne 'Nx') { $brandArguments += "-p:Brand=$Brand" }
$app = Join-Path $OutDir "$Arch\app"
$setup = Join-Path $OutDir "$Arch\setup"

dotnet publish (Join-Path $repoRoot 'app\Nx.Desktop\Nx.Desktop.csproj') -c Release -r "win-$Arch" -o $app "-p:Version=$Version" @brandArguments
dotnet publish (Join-Path $repoRoot 'installer\Nx.Install\Nx.Install.csproj') -c Release -r "win-$Arch" -o $setup "-p:Version=$Version" @brandArguments
Remove-Item "$app\*", "$setup\*" -Include *.pdb, *.xml -Recurse

$imports = Join-Path $PSScriptRoot 'check-windows-imports.cs'
dotnet run $imports -- --arch $Arch $app $setup
if ($Arch -eq 'x86') {
    # The check's proof of itself: against Windows 7 it has something to say.
    dotnet run $imports -- --arch $Arch --floor 6.1 --expect WaitOnAddress --expect SetDefaultDllDirectories $app $setup
}

# What only the published program can show: a library that is missing, or a type that was trimmed away.
$wow64 = $Arch -eq 'x86'
Test-AppStart (Join-Path $app "$name.exe") $wow64
if ($Pictures) {
    $null = New-Item -ItemType Directory -Path $Pictures -Force
    Test-AppStart (Join-Path $app "$name.exe") $wow64 -Picture (Join-Path $Pictures "app-$Arch-first.png")
    Test-AppStart (Join-Path $app "$name.exe") $wow64 -Arguments '--showcase' -Picture (Join-Path $Pictures "app-$Arch-showcase.png")
    # Both ways a Windows 10 computer draws. The build says which way the starts above took by themselves.
    Write-Host "Windows build of this computer: $([Environment]::OSVersion.Version.Build)"
    Test-AppStart (Join-Path $app "$name.exe") $wow64 -Arguments '--showcase', '--drawing=software' -Picture (Join-Path $Pictures "app-$Arch-software.png")
    # Redirection needs the graphics card, which a runner may not have.
    Test-AppStart (Join-Path $app "$name.exe") $wow64 -Arguments '--showcase', '--drawing=redirection' -Picture (Join-Path $Pictures "app-$Arch-redirection.png") -PictureOptional
}

Assert-That (Test-Path (Join-Path $setup "$name-Install.exe")) "the $Arch installer is one file to sign and pack"
Get-ChildItem $app, $setup -File -Recurse | Measure-Object Length -Sum | ForEach-Object {
    Write-Host ('{0} {1}: {2} files, {3:N0} MB' -f $name, $Arch, $_.Count, ($_.Sum / 1MB))
}
