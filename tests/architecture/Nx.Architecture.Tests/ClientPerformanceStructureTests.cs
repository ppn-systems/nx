// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.IO;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Locks the client hot-path rule that view models never fold the search query once per candidate.
/// File-based on purpose: the architecture project does not reference the UI projects.
/// </summary>
public sealed class ClientPerformanceStructureTests
{
    [Fact]
    public void ViewModels_NeverFoldTheQueryPerCandidate()
    {
        string root = Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.ViewModels");
        foreach (string file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(root, file);
            if (relative.StartsWith("obj", System.StringComparison.Ordinal) || relative.StartsWith("bin", System.StringComparison.Ordinal))
            {
                continue;
            }

            Assert.DoesNotContain("ContainsFolded(", File.ReadAllText(file), System.StringComparison.Ordinal);
        }
    }
}
