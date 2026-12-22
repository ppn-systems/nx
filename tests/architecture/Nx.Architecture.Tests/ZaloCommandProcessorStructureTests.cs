// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Keeps the Zalo command processor to claiming and dispatching; each command family has its own handler.</summary>
public sealed class ZaloCommandProcessorStructureTests
{
    private const string Commands = "satellites/Nx.Connector.Zalo/Commands/";

    [Fact]
    public void Processor_OnlyClaimsAndDispatches()
    {
        string processor = Read("ZaloCommandProcessor.cs");

        Assert.Contains("ClaimConnectorCommandsAsync(", processor, StringComparison.Ordinal);
        foreach (string forbidden in new[] { "StartQrLoginAsync(", "SendSeenAsync(", "UndoMessageAsync(", "SaveSessionMaterialAsync(", "RecordChannelAccountEventAsync(" })
        {
            Assert.DoesNotContain(forbidden, processor, StringComparison.Ordinal);
        }

        foreach (string file in new[] { "ZaloCommandResultWriter.cs", "ZaloAccountAuditor.cs", "ZaloLoginCommandHandler.cs", "ZaloAccountCommandHandler.cs", "ZaloThreadCommandHandler.cs" })
        {
            Assert.DoesNotContain("ClaimConnectorCommandsAsync(", Read(file), StringComparison.Ordinal);
        }
    }

    private static string Read(string file) => File.ReadAllText(Path.Combine(RepositoryLayout.Root, Commands + file));
}
