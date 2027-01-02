// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Nx.Architecture.Tests.Client;

/// <summary>Native launches happen only in the Shell platform layer, never in a UI project.</summary>
public sealed class AttachmentCardStructureTests
{
    [Fact]
    public void ViewLayer_DoesNotLaunchProcessesDirectly()
    {
        foreach (string project in new[] { "Nx.UI.Components", "Nx.UI.ViewModels", "Nx.UI.Core", "Nx.Releases" })
        {
            string dir = Path.Combine(RepositoryLayout.Root, "ui", project);
            foreach (string file in Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories)
                .Where(f => (f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".axaml", StringComparison.Ordinal))
                    && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                    && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)))
            {
                string text = File.ReadAllText(file);
                Assert.DoesNotContain("Process.Start", text, StringComparison.Ordinal);
                Assert.DoesNotContain("explorer.exe", text, StringComparison.Ordinal);
            }
        }
    }
}
