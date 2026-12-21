// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Locks the Zalo history backfill wiring: coordinator, edge detection, write path, clock and bounds.</summary>
public sealed class ZaloBackfillStructureTests
{
    private const string Root = "satellites/Nx.Connector.Zalo/";

    [Fact]
    public void Runtime_BackfillsThroughTheCoordinator_OnLoginAndOnReconnect()
    {
        string text = Read(Root + "Runtime/ZaloAccountRuntime.cs");

        Assert.Contains("ZaloBackfillTrigger.Login", text, StringComparison.Ordinal);
        Assert.Contains("ZaloBackfillTrigger.Reconnect", text, StringComparison.Ordinal);
        Assert.Contains("_wasDown", text, StringComparison.Ordinal);
        Assert.DoesNotContain("BackfillAsync(", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Runtime_ReconnectRequest_LivesInTheStatusReader()
    {
        string text = Read(Root + "Runtime/ZaloAccountRuntime.cs");
        int start = text.IndexOf("private async Task ReadStatusesAsync", StringComparison.Ordinal);
        Assert.True(start >= 0, "ReadStatusesAsync not found.");
        int end = text.IndexOf("private async Task", start + 1, StringComparison.Ordinal);
        Assert.True(end > start, "No method follows ReadStatusesAsync.");

        Assert.Contains("ZaloBackfillTrigger.Reconnect", text[start..end], StringComparison.Ordinal);
    }

    [Fact]
    public void GetLastMessagesAsync_IsCalledOnce_InTheRuntime_AndNowhereElseInTheConnector()
    {
        string[] owners = Directory
            .EnumerateFiles(Path.Combine(RepositoryLayout.Root, "satellites", "Nx.Connector.Zalo"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .Where(f => File.ReadAllText(f).Contains("GetLastMessagesAsync", StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .ToArray()!;

        Assert.Equal(["ZaloAccountRuntime.cs"], owners);
        string runtime = Read(Root + "Runtime/ZaloAccountRuntime.cs");
        Assert.Equal(1, runtime.Split("GetLastMessagesAsync", StringSplitOptions.None).Length - 1);
    }

    [Fact]
    public void GetGroupHistoryAsync_IsCalledOnce_InTheRuntime_AndNowhereElseInTheConnector()
    {
        string[] owners = Directory
            .EnumerateFiles(Path.Combine(RepositoryLayout.Root, "satellites", "Nx.Connector.Zalo"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .Where(f => File.ReadAllText(f).Contains("GetGroupHistoryAsync", StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .ToArray()!;

        Assert.Equal(["ZaloAccountRuntime.cs"], owners);
        string runtime = Read(Root + "Runtime/ZaloAccountRuntime.cs");
        Assert.Equal(1, runtime.Split("GetGroupHistoryAsync", StringSplitOptions.None).Length - 1);
    }

    [Theory]
    [InlineData("GetCloudMessagesAsync")]
    [InlineData("GetAllGroupsAsync")]
    [InlineData("ZaloGroupDirectory")]
    public void GroupHistory_NeverUsesTheCloudPagingOrGroupListCalls_InTheCoordinatorOrPolicy(string forbidden)
    {
        Assert.DoesNotContain(forbidden, Read(Root + "Runtime/ZaloBackfillCoordinator.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain(forbidden, Read(Root + "Runtime/ZaloBackfillPolicy.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void GroupPhase_UsesTheHttp429OnlyMatcher()
        => Assert.Contains("ZaloMarkerAccountThrottle.LooksLikeBlock(", Read(Root + "Runtime/ZaloBackfillCoordinator.cs"), StringComparison.Ordinal);

    [Theory]
    [InlineData("MaxGroupsPerPass = 10")]
    [InlineData("MaxEventsPerGroup = 50")]
    [InlineData("MaxTrackedGroups = 64")]
    [InlineData("FromSeconds(2)")]
    public void GroupPhase_BoundsAreTheDocumentedOnes(string token)
        => Assert.Contains(token, Read(Root + "Runtime/ZaloBackfillPolicy.cs"), StringComparison.Ordinal);

    [Theory]
    [InlineData("groupId")]
    [InlineData("threadId")]
    [InlineData("text")]
    [InlineData("name")]
    [InlineData("senderId")]
    [InlineData("uid")]
    [InlineData("content")]
    public void GroupBackfill_LogCarriesNoContent(string parameter)
    {
        string declaration = Read(Root + "Internal/Logging.cs")
            .Split('\n')
            .Single(static l => l.Contains("void BackfillGroupsCompleted(", StringComparison.Ordinal));

        Assert.DoesNotContain(" " + parameter + ",", declaration, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(" " + parameter + ")", declaration, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("IInboundEventStore")]
    [InlineData("TryEnqueueInboundEventAsync")]
    [InlineData("Nx.Infrastructure")]
    [InlineData("Nx.Abstractions")]
    [InlineData("NpgsqlConnection")]
    [InlineData("INSERT")]
    public void Coordinator_NeverBypassesTheInboundWritePath(string forbidden)
    {
        Assert.DoesNotContain(forbidden, Read(Root + "Runtime/ZaloBackfillCoordinator.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain(forbidden, Read(Root + "Runtime/ZaloBackfillPolicy.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void Runtime_PassesTheMapperIntoTheCoordinator()
        => Assert.Contains("_services.Inbound.HandleAsync(", Read(Root + "Runtime/ZaloAccountRuntime.cs"), StringComparison.Ordinal);

    [Theory]
    [InlineData("DateTime.UtcNow")]
    [InlineData("DateTimeOffset.UtcNow")]
    [InlineData("DateTime.Now")]
    [InlineData("Thread.Sleep(")]
    [InlineData("Stopwatch.GetTimestamp")]
    public void Backfill_UsesTheInjectedClock(string forbidden)
    {
        Assert.DoesNotContain(forbidden, Read(Root + "Runtime/ZaloBackfillCoordinator.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain(forbidden, Read(Root + "Runtime/ZaloBackfillPolicy.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void Coordinator_TakesATimeProvider()
        => Assert.Contains("TimeProvider", Read(Root + "Runtime/ZaloBackfillCoordinator.cs"), StringComparison.Ordinal);

    [Theory]
    [InlineData("FromHours(72)")]
    [InlineData("MaxEventsPerPass = 200")]
    [InlineData("DeepQueueThreshold = 512")]
    [InlineData("FromSeconds(60)")]
    [InlineData("FromMinutes(2)")]
    [InlineData("FromMinutes(30)")]
    public void Backfill_PolicyConstants_AreTheDocumentedBounds(string token)
        => Assert.Contains(token, Read(Root + "Runtime/ZaloBackfillPolicy.cs"), StringComparison.Ordinal);

    [Theory]
    [InlineData("text")]
    [InlineData("name")]
    [InlineData("phone")]
    [InlineData("threadId")]
    [InlineData("senderId")]
    [InlineData("uid")]
    [InlineData("content")]
    [InlineData("body")]
    public void Backfill_LogsCarryNoContent(string parameter)
    {
        string[] declarations = [.. Read(Root + "Internal/Logging.cs")
            .Split('\n')
            .Where(static l => l.Contains("public static partial void Backfill", StringComparison.Ordinal))];

        Assert.Equal(5, declarations.Length);
        foreach (string declaration in declarations)
        {
            Assert.DoesNotContain(" " + parameter + ",", declaration, StringComparison.Ordinal);
            Assert.DoesNotContain(" " + parameter + ")", declaration, StringComparison.Ordinal);
        }
    }

    private static string Read(string relative)
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative.Replace('/', Path.DirectorySeparatorChar)));
}
