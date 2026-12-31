// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests.Omnichannel;

/// <summary>Zalo conversation marker sync has a kill switch (account-ban risk); only the connector composition applies the switch.</summary>
public sealed class ConversationMarkerStructureTests
{
    [Fact]
    public void MarkerSync_FlusherAndPullerAreBuiltOnlyBehindTheSwitch()
    {
        string program = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "satellites", "Nx.Connector.Zalo", "Program.cs"))
            .ReplaceLineEndings("\n");

        int guard = program.IndexOf("if (options.ConversationMarkerSyncEnabled)", StringComparison.Ordinal);
        Assert.True(guard >= 0, "The marker sync switch is not checked.");
        int close = program.IndexOf("\n                }\n", guard, StringComparison.Ordinal);
        Assert.True(close > guard, "The kill-switch block has no end.");

        foreach (string creation in new[] { "new ZaloConversationMarkerFlusher(", "new ZaloConversationMarkerPuller(" })
        {
            int first = program.IndexOf(creation, StringComparison.Ordinal);
            Assert.True(first > guard && first < close, creation + " must be inside the kill-switch block.");
            Assert.Equal(first, program.LastIndexOf(creation, StringComparison.Ordinal));
        }
    }
}
