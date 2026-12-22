// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Keeps the contact merge-chain walk in SQL: Application and Handlers never follow merge pointers themselves.</summary>
public sealed class ContactMergeChainStructureTests
{
    [Fact]
    public void MergeChainWalk_IsNotReimplementedInApplicationOrHandlers()
    {
        foreach (string project in new[] { "Nx.Application", "Nx.Handlers" })
        {
            string root = Path.Combine(RepositoryLayout.Root, "server", project);
            foreach (string file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(root, file);
                if (relative.StartsWith("obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                    || relative.StartsWith("bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                {
                    continue;
                }

                string text = File.ReadAllText(file);
                foreach (string forbidden in new[] { "merged_into", "MergedInto" })
                {
                    Assert.False(text.Contains(forbidden, StringComparison.OrdinalIgnoreCase), $"{file} must not contain '{forbidden}'.");
                }
            }
        }
    }
}
