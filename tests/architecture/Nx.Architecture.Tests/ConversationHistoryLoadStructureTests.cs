// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Locks the on-demand older-history path: platform-neutral server, one provider call site, kill switch off, one seq rule.</summary>
public sealed class ConversationHistoryLoadStructureTests
{
    private const string Zalo = "satellites/Nx.Connector.Zalo/";

    [Fact]
    public void NoChannelKindBranching_InHistoryServerAndHandlers()
    {
        foreach (string path in new[]
        {
            "server/Nx.Application/Omnichannel/Conversations/ConversationHistoryService.cs",
            "server/Nx.Handlers/Omnichannel/OmnichannelHistoryHandlers.cs",
            "server/Nx.Domain/Omnichannel/InboundPlacementPolicy.cs",
        })
        {
            Assert.DoesNotContain("ChannelKind.", Read(path), StringComparison.Ordinal);
        }

        string relay = Read("server/Nx.Host/Omnichannel/OmnichannelEventRelay.cs");
        int start = relay.IndexOf("private async Task RelayHistoryFetchFinishedAsync", StringComparison.Ordinal);
        Assert.True(start >= 0, "RelayHistoryFetchFinishedAsync not found.");
        int end = relay.IndexOf("private async Task", start + 1, StringComparison.Ordinal);
        Assert.True(end > start, "No method follows RelayHistoryFetchFinishedAsync.");
        Assert.DoesNotContain("ChannelKind", relay[start..end], StringComparison.Ordinal);
        Assert.Contains("AcceptsHistoryPaging(", Read("server/Nx.Application/Omnichannel/Conversations/ConversationHistoryService.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void GetCloudMessagesAsync_IsNamedOnlyInTheSessionApi_AndGetGroupHistoryAsyncOnlyInTheRuntime()
    {
        string[] cloudOwners = [.. ConnectorFiles()
            .Where(f => File.ReadAllText(f).Contains("GetCloudMessagesAsync", StringComparison.Ordinal))
            .Select(f => Path.GetRelativePath(Path.Combine(RepositoryLayout.Root, "satellites", "Nx.Connector.Zalo"), f).Replace('\\', '/'))];
        Assert.Equal(["Runtime/ZaloClientFactory.cs"], cloudOwners);

        string[] groupOwners = [.. ConnectorFiles()
            .Where(f => File.ReadAllText(f).Contains("GetGroupHistoryAsync", StringComparison.Ordinal))
            .Select(static f => Path.GetFileName(f))];
        Assert.Equal(["ZaloAccountRuntime.cs"], groupOwners);

        string handler = Read(Zalo + "Commands/ZaloHistoryCommandHandler.cs");
        foreach (string banned in new[]
        {
            "GetCloudMessagesAsync", "GetGroupHistoryAsync", "GetLastMessagesAsync", "GetAllGroupsAsync", "IInboundEventStore",
            "TryEnqueueInboundEventAsync", "INSERT", "NpgsqlConnection", "Thread.Sleep(", "DateTime.UtcNow",
        })
        {
            Assert.DoesNotContain(banned, handler, StringComparison.Ordinal);
        }

        foreach (string required in new[] { "ZaloInboundMapper.FromHistory(", "LooksLikeBlock(", "AcceptsHistoryPaging(" })
        {
            Assert.Contains(required, handler, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void HistoryHandlerIsDisabledByDefault()
    {
        string options = Read(Zalo + "Configuration/ZaloConnectorOptions.cs");
        Assert.Contains("HistoryLoadVariable = \"NX_ZALO_HISTORY_LOAD\"", options, StringComparison.Ordinal);
        Assert.Contains("public bool HistoryLoadEnabled { get; init; }", options, StringComparison.Ordinal);
        Assert.Contains("options.HistoryLoadEnabled", Read(Zalo + "Program.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void PlacementRuleIsTheOnlyPlaceThatAllocatesSeq()
    {
        string store = Read("server/Nx.Infrastructure/Persistence/Omnichannel/PostgresInboundMessageStore.cs");

        Assert.Contains("InboundPlacementPolicy.Decide(", store, StringComparison.Ordinal);
        Assert.Contains("InboundPlacementPolicy.Allocate(", store, StringComparison.Ordinal);
        Assert.DoesNotContain("lastSeq + 1", store, StringComparison.Ordinal);
    }

    [Fact]
    public void FanOutNeverRoutesAPrependedRow()
    {
        string fanOut = Read("server/Nx.Application/Omnichannel/Inbound/InboundMessageFanOut.cs");
        int start = fanOut.IndexOf("public async Task PublishCommittedAsync", StringComparison.Ordinal);
        Assert.True(start >= 0, "PublishCommittedAsync not found.");
        int prepended = fanOut.IndexOf("InboundPlacement.Prepended", start, StringComparison.Ordinal);
        int route = fanOut.IndexOf("this.RouteAsync(", start, StringComparison.Ordinal);

        Assert.True(prepended > start, "PublishCommittedAsync does not check InboundPlacement.Prepended.");
        Assert.True(prepended < route, "The prepended check must come before routing.");
    }

    [Fact]
    public void HistoryContractsAreWired()
    {
        Assert.Contains(
            "IPacketContext<LoadOlderConversationHistory>",
            Read("server/Nx.Handlers/Omnichannel/OmnichannelHistoryHandlers.cs"),
            StringComparison.Ordinal);
        Assert.Contains(
            "PublishConversationHistoryFetchFinishedAsync(",
            Read("server/Nx.Host/Omnichannel/OmnichannelEventRelay.cs"),
            StringComparison.Ordinal);
        Assert.Contains(
            "ConversationHistoryFetchFinishedEvent",
            Read("server/Nx.Handlers/Realtime/OmnichannelRealtimeNotifier.cs"),
            StringComparison.Ordinal);
        Assert.Contains("OmnichannelHistoryHandlers", Read("server/Nx.Host/Composition/HandlerRegistration.cs"), StringComparison.Ordinal);
    }

    private static string[] ConnectorFiles()
        => [.. Directory
            .EnumerateFiles(Path.Combine(RepositoryLayout.Root, "satellites", "Nx.Connector.Zalo"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal))];

    private static string Read(string relativePath) => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relativePath));
}
