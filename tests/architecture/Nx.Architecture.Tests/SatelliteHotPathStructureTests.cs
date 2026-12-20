// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Text guards keeping connector NOTIFY parsing allocation-free and dead Zalo members deleted.</summary>
public sealed class SatelliteHotPathStructureTests
{
    private static string Read(string relative) => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative));

    [Theory]
    [InlineData("satellites/Nx.Connector.Zalo/Runtime/ZaloConnectorSupervisor.cs")]
    [InlineData("satellites/Nx.Connector.Messenger/Runtime/MessengerConnectorSupervisor.cs")]
    public void ConnectorSupervisors_ParseNotificationsWithSharedZeroAllocationReader(string path)
    {
        string text = Read(path);

        Assert.Contains("NotificationPayload.TryRead", text, StringComparison.Ordinal);
        Assert.DoesNotContain(".Split(':')", text, StringComparison.Ordinal);
    }

    [Fact]
    public void NotificationPayload_LivesInTheDependencyFreeRuntimeLibrary()
    {
        string path = Path.Combine(RepositoryLayout.Root, "satellites/Nx.Satellites.Runtime/NotificationPayload.cs");
        Assert.True(File.Exists(path));
        string text = File.ReadAllText(path);

        foreach (string forbidden in new[] { "Nx.Abstractions", "Nx.Domain", "Nx.Contracts", ".Split(", "Substring(", "System.Linq" })
        {
            Assert.DoesNotContain(forbidden, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ZaloInboundMapper_DeclaresNoWriteOnlyCounters()
    {
        string text = Read("satellites/Nx.Connector.Zalo/Inbound/ZaloInboundMapper.cs");

        foreach (string forbidden in new[] { "long Enqueued", "long Duplicates", "_enqueued", "_duplicates" })
        {
            Assert.DoesNotContain(forbidden, text, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("DroppedGroup", text, StringComparison.Ordinal);
        Assert.DoesNotContain("GroupDropped", Read("satellites/Nx.Connector.Zalo/Internal/Logging.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void ZaloAccountRuntime_DeclaresNoTestOnlyIsStopped()
        => Assert.DoesNotContain("IsStopped", Read("satellites/Nx.Connector.Zalo/Runtime/ZaloAccountRuntime.cs"), StringComparison.Ordinal);
}
