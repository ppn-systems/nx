# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
#
# Tests in a 32-bit test host on a 64-bit Windows: the key exchange, encryption and a request with its reply against a
# Host in the same process, and the local database. Fetches the 32-bit .NET runtimes into WorkDir.

param(
    [Parameter(Mandatory = $true)][string]$WorkDir
)

. (Join-Path $PSScriptRoot 'windows-common.ps1')

$null = New-Item -ItemType Directory -Path $WorkDir -Force
$work = (Resolve-Path $WorkDir).Path
$runtimes = Join-Path $work 'dotnet-x86'
$install = Join-Path $work 'dotnet-install.ps1'
Invoke-WebRequest https://dot.net/v1/dotnet-install.ps1 -OutFile $install
foreach ($runtime in 'dotnet', 'aspnetcore') {
    pwsh -NoProfile -File $install -Runtime $runtime -Channel 10.0 -Architecture x86 -InstallDir $runtimes -NoPath
}

# Loaded by every .NET process before it starts: each writes down whether it is a 32-bit one.
$hook = Join-Path $work 'Bitness.dll'
Add-Type -OutputAssembly $hook -TypeDefinition @'
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

internal static class StartupHook
{
    [DllImport("kernel32.dll")]
    private static extern bool IsWow64Process(IntPtr process, out bool wow64);

    public static void Initialize()
    {
        string log = Environment.GetEnvironmentVariable("NX_BITNESS_LOG");
        bool wow64;
        if (!string.IsNullOrEmpty(log) && IsWow64Process(Process.GetCurrentProcess().Handle, out wow64))
        {
            File.AppendAllText(log + "." + Process.GetCurrentProcess().Id, (wow64 ? "32 " : "64 ") + Environment.CommandLine);
        }
    }
}
'@

$runs = @(
    @{ Name = 'wire'; Project = 'tests\server\Nx.Host.Tests\Nx.Host.Tests.csproj'; Filter = 'FullyQualifiedName~WireHelloWebSocketIntegrationTests' }
    @{ Name = 'localstore'; Project = 'tests\app\Nx.UI.Tests\Nx.UI.Tests.csproj'; Filter = 'FullyQualifiedName~LocalStore' }
)
foreach ($test in $runs) {
    $project = Join-Path $repoRoot $test.Project
    dotnet build $project -c Release

    $results = Join-Path $work $test.Name
    $env:DOTNET_ROOT_X86 = $runtimes
    ${env:DOTNET_ROOT(x86)} = $runtimes
    $env:DOTNET_STARTUP_HOOKS = $hook
    $env:NX_BITNESS_LOG = Join-Path $results 'bitness'
    $null = New-Item -ItemType Directory -Path $results -Force
    try {
        dotnet test $project -c Release --no-build --verbosity minimal --filter $test.Filter `
            --logger 'trx;LogFileName=results.trx' --results-directory $results -- RunConfiguration.TargetPlatform=x86
    } finally {
        Remove-Item env:DOTNET_ROOT_X86, 'env:DOTNET_ROOT(x86)', env:DOTNET_STARTUP_HOOKS, env:NX_BITNESS_LOG
    }

    [xml]$trx = Get-Content (Join-Path $results 'results.trx')
    $counters = $trx.TestRun.ResultSummary.Counters
    Assert-That ([int]$counters.passed -gt 0) "$($test.Name): $($counters.passed) of $($counters.total) tests passed, not none"
    Assert-That ([int]$counters.failed -eq 0) "$($test.Name): no test failed"

    $processes = @(Get-ChildItem $results -Filter 'bitness.*' | ForEach-Object { Get-Content $_.FullName -Raw })
    $hosts = @($processes | Where-Object { $_ -match 'testhost(\.x86)?\.(dll|exe)' })
    Write-Host "processes of the run:`n  $($processes -join "`n  ")"
    Assert-That ($hosts.Count -gt 0 -and @($hosts | Where-Object { -not $_.StartsWith('32 ') }).Count -eq 0) `
        "$($test.Name): the test host is a 32-bit process"
}
