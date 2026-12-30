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
if ($Pictures) { $null = New-Item -ItemType Directory -Path $Pictures -Force }
Test-AppStart (Join-Path $app "$name.exe") $wow64 -Diagnostics $Pictures
if ($Pictures) {
    Test-AppStart (Join-Path $app "$name.exe") $wow64 -Diagnostics $Pictures -Picture (Join-Path $Pictures "app-$Arch-first.png")
    Test-AppStart (Join-Path $app "$name.exe") $wow64 -Diagnostics $Pictures -Arguments '--showcase' -Picture (Join-Path $Pictures "app-$Arch-showcase.png")
    # Both ways a Windows 10 computer draws. The build says which way the starts above took by themselves.
    Write-Host "Windows build of this computer: $([Environment]::OSVersion.Version.Build)"
    Test-AppStart (Join-Path $app "$name.exe") $wow64 -Diagnostics $Pictures -Arguments '--showcase', '--drawing=software' -Picture (Join-Path $Pictures "app-$Arch-software.png")
    # Redirection needs the graphics card, which a runner may not have.
    Test-AppStart (Join-Path $app "$name.exe") $wow64 -Diagnostics $Pictures -Arguments '--showcase', '--drawing=redirection' -Picture (Join-Path $Pictures "app-$Arch-redirection.png") -PictureOptional
}

# The start check's proof of itself, in CI and once: stand-in programs that fail in each of the ways it names.
if ($Pictures -and $Arch -eq 'x64') {
    $proof = Join-Path $OutDir 'start-check'
    $null = New-Item -ItemType Directory -Path $proof -Force
    $standIn = Join-Path $proof 'standin.exe'
    Set-Content -Path (Join-Path $proof 'standin.cs') -Value @'
using System.Threading;
using System.Windows.Forms;

static class StandIn
{
    static int Main(string[] args)
    {
        if (args[0] == "ends") return 7;
        if (args[0] == "nowindow") { Thread.Sleep(120000); return 0; }
        Thread.Sleep(int.Parse(args[1]));
        Application.Run(new Form { Text = "Stand-in" });
        return 0;
    }
}
'@
    & "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 `
        /reference:System.Windows.Forms.dll "/out:$standIn" (Join-Path $proof 'standin.cs')

    Assert-Fails { Test-AppStart $standIn $false -Arguments 'nowindow' -WindowSeconds 3 -Diagnostics $proof } `
        'shows no window after 3 seconds' 'a program that opens no window'
    Assert-That (@(Get-ChildItem $proof -Filter 'failed-start-screen-*.png').Count -eq 1) 'with a picture of the screen'
    Assert-Fails { Test-AppStart $standIn $false -Arguments 'ends' } 'ended by itself with code 7' 'a program that ends by itself'
    $said = Test-AppStart $standIn $false -Arguments 'late', '3000' -ExpectedSeconds 1 6>&1 | Out-String
    # Indented, so that the warning of the stand-in does not become one of the job.
    Write-Host ($said -replace '(?m)^', '  stand-in: ')
    Assert-That ($said -match '::warning::.* showed its window after') 'a program that shows its window late passes with a warning'
    Assert-Fails {
        Test-AppStart $standIn $false -Arguments 'late', '0' -ExpectedSeconds 1 -Picture (Join-Path $proof 'ended.png') `
            -PictureOptional -BeforePicture { param($process) $process.Kill(); $process.WaitForExit() }
    } 'ended by itself' 'a program that ends while its optional picture is taken'
}

Assert-That (Test-Path (Join-Path $setup "$name-Install.exe")) "the $Arch installer is one file to sign and pack"
Get-ChildItem $app, $setup -File -Recurse | Measure-Object Length -Sum | ForEach-Object {
    Write-Host ('{0} {1}: {2} files, {3:N0} MB' -f $name, $Arch, $_.Count, ($_.Sum / 1MB))
}
