// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Keeps message edit and recall rules in the pure Domain <c>MessageMutationPolicy</c>.</summary>
public sealed class MessageMutationBoundaryTests
{
    private const string PolicyFile = "server/Nx.Domain/Chat/MessageMutationPolicy.cs";

    [Fact]
    public void MutationRules_LiveOnlyInDomain()
    {
        string root = RepositoryLayout.Root;
        foreach (string dir in new[] { "server/Nx.Application", "server/Nx.Infrastructure" })
        {
            foreach (string file in Directory.EnumerateFiles(Path.Combine(root, dir), "*.cs", SearchOption.AllDirectories))
            {
                string text = File.ReadAllText(file);
                Assert.DoesNotContain(" DecideEdit(", text.Replace("MessageMutationPolicy.DecideEdit(", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
                Assert.DoesNotContain(" DecideRecall(", text.Replace("MessageMutationPolicy.DecideRecall(", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
            }
        }

        string policy = Path.GetFullPath(Path.Combine(root, PolicyFile.Replace('/', Path.DirectorySeparatorChar)));
        foreach (string dir in new[] { "server", "tests/server/Nx.Server.TestDoubles" })
        {
            foreach (string file in Directory.EnumerateFiles(Path.Combine(root, dir), "*.cs", SearchOption.AllDirectories))
            {
                if (string.Equals(Path.GetFullPath(file), policy, StringComparison.Ordinal))
                {
                    continue;
                }

                Assert.DoesNotContain("<= authorWindow", File.ReadAllText(file), StringComparison.Ordinal);
            }
        }
    }
}
