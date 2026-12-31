// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests.Omnichannel;

/// <summary>Zalo older-history loading has a kill switch; only the connector composition passes the switch to the handler.</summary>
public sealed class ConversationHistoryLoadStructureTests
{
    [Fact]
    public void HistoryLoad_TheHandlerReceivesTheSwitch()
    {
        string program = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "satellites", "Nx.Connector.Zalo", "Program.cs"));

        string line = Assert.Single(
            program.Split('\n'),
            static l => l.Contains("new(connectorCommands", StringComparison.Ordinal) && l.Contains("ZaloHistoryCommandHandler", StringComparison.Ordinal));
        Assert.Contains("options.HistoryLoadEnabled,", line, StringComparison.Ordinal);
    }
}
