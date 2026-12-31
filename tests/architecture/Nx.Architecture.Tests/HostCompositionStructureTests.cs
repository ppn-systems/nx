// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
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
        foreach (string path in RepositoryLayout.SourceFiles(Host))
        {
            string text = File.ReadAllText(path);
            foreach (string token in forbidden)
            {
                Assert.False(text.Contains(token, StringComparison.Ordinal), $"{path} must not contain {token}.");
            }
        }
    }
}
