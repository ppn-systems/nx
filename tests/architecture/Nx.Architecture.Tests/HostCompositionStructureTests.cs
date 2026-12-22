// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Guards the <c>Nx.Host</c> composition: a pinned startup side-effect order and no reflection service location.
/// </summary>
public sealed class HostCompositionStructureTests
{
    private static string Host => Path.Combine(RepositoryLayout.Root, "server", "Nx.Host");

    private static string Read(string relative) => File.ReadAllText(Path.Combine(Host, relative));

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
