// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Enforces the split of the <c>Nx.Host</c> composition roots: <c>Program.Main</c> and <c>Startup.BuildCore</c> delegate
/// to per-area composition classes, with pinned line budgets, a pinned startup side-effect order and no reflection service location.
/// </summary>
public sealed class HostCompositionStructureTests
{
    // Pinned to the measured size after the split; a budget is only ever lowered.
    private static readonly (string File, int MaxLines)[] s_budgets =
    [
        ("Program.cs", 113),
        ("Startup.cs", 187),
        ("Composition/HostPreflight.cs", 42),
        ("Composition/PostgresHost.cs", 156),
        ("Composition/PostgresStores.cs", 79),
        ("Composition/StorageComposition.cs", 64),
        ("Composition/StorageServices.cs", 24),
        ("Composition/HostWorkers.cs", 165),
        ("Composition/HandlerRegistration.cs", 143),
        ("Composition/HostServices.cs", 58),
        ("Composition/DispatchPipeline.cs", 49),
        ("Composition/ResumeGateComposition.cs", 31),
    ];

    private static string Host => Path.Combine(RepositoryLayout.Root, "server", "Nx.Host");

    private static string Read(string relative) => File.ReadAllText(Path.Combine(Host, relative));

    [Fact]
    public void HostCompositionFiles_StayWithinBudget()
    {
        foreach ((string file, int max) in s_budgets)
        {
            string path = Path.Combine(Host, file);
            Assert.True(File.Exists(path), $"{file} must exist.");
            int lines = File.ReadLines(path).Count();
            Assert.True(lines <= max, $"{file} has {lines} lines (max {max}).");
        }
    }

    [Fact]
    public void ProgramAndStartup_ComposeOnlyThroughCompositionClasses()
    {
        string program = Read("Program.cs");
        foreach (string forbidden in new[] { "new Postgres", "MapHandlers(", "new HmacKeccakStorageTicketSigner", "new OmnichannelInboundWorker", "new ServerBootstrapService" })
        {
            Assert.DoesNotContain(forbidden, program, StringComparison.Ordinal);
        }

        string startup = Read("Startup.cs");
        int mapHandlers = startup.Split("MapHandlers(", StringSplitOptions.None).Length - 1;
        Assert.Equal(1, mapHandlers);
        Assert.Contains("MapHandlers(() => new WireHelloHandlers(", startup, StringComparison.Ordinal);
    }

    [Fact]
    public void HostWorkers_Start_ValidatesRoutingBeforeConstructingInboundWorker()
    {
        string workers = Read("Composition/HostWorkers.cs");
        int validation = workers.IndexOf("ArgumentNullException.ThrowIfNull(routing", StringComparison.Ordinal);
        int inboundConstruction = workers.IndexOf("OmnichannelInboundWorker inboundWorker = new(", StringComparison.Ordinal);
        Assert.True(validation >= 0 && inboundConstruction >= 0, "Start must validate routing and construct the inbound worker.");
        Assert.True(validation < inboundConstruction, "Every throwing validation must run before the inbound worker is constructed.");
        Assert.DoesNotContain("?? throw", workers[inboundConstruction..], StringComparison.Ordinal);
    }

    [Fact]
    public void PostgresHost_KeepsStartupSideEffectOrder()
    {
        string host = Read("Composition/PostgresHost.cs");
        string[] ordered =
        [
            "PostgresRuntimeRoleGuard.InspectAsync",
            "SqlMigrationRunner.MigrateAsync",
            "PostgresStores.Create",
            "BootstrapAsync",
            "Startup.BuildHost(",
            "HostWorkers.Start(",
        ];

        int previous = -1;
        foreach (string token in ordered)
        {
            int index = host.IndexOf(token, StringComparison.Ordinal);
            Assert.True(index > previous, $"{token} must appear after the previous step in PostgresHost.cs.");
            previous = index;
        }
    }

    [Fact]
    public void HostProjectFiles_UseNoReflectionServiceLocation()
    {
        string[] forbidden = ["Activator.CreateInstance", "GetTypes()", "Assembly.GetExecutingAssembly", "ServiceCollection", "AddScoped", "AddSingleton", "AddTransient"];
        foreach (string path in Directory.EnumerateFiles(Host, "*.cs", SearchOption.AllDirectories)
            .Where(static p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)))
        {
            string text = File.ReadAllText(path);
            foreach (string token in forbidden)
            {
                Assert.False(text.Contains(token, StringComparison.Ordinal), $"{path} must not contain {token}.");
            }
        }
    }
}
