// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Guards the <c>Nx.Host</c> composition: no reflection service location.
/// </summary>
public sealed class HostCompositionStructureTests
{
    private static string Host => Path.Combine(RepositoryLayout.Root, "server", "Nx.Host");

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
