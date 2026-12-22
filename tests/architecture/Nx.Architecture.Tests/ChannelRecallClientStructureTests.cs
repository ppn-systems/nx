// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Keeps the Zalo agent recall rules in one policy. File-based: the architecture project does not reference the UI projects.</summary>
public sealed class ChannelRecallClientStructureTests
{
    [Fact]
    public void ChannelRecall_RulesLiveOnlyInThePolicy()
    {
        string[] dirs =
        [
            Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.ViewModels", "Workspace"),
            Path.Combine(RepositoryLayout.Root, "app", "Nx.Shell", "Services"),
        ];
        foreach (string file in dirs.SelectMany(static d => Directory.EnumerateFiles(d, "*.cs", SearchOption.AllDirectories)))
        {
            string text = File.ReadAllText(file);
            Assert.DoesNotContain("ChannelRecallWindow", text, StringComparison.Ordinal);
            // Unrelated 24 h constants exist (e.g. mute delay); only recall code must not repeat the window.
            if (text.Contains("Recall", StringComparison.Ordinal))
            {
                Assert.DoesNotContain("FromHours(24)", text, StringComparison.Ordinal);
            }
        }
    }
}
