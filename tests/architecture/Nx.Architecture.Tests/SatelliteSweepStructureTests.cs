// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.IO;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Text guards keeping the connector sweeps on the shared per-organization account reader.</summary>
public sealed class SatelliteSweepStructureTests
{
    private static string Read(string relative) => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative));

    [Theory]
    [InlineData("satellites/Nx.Connector.Zalo/Runtime/ZaloConnectorSupervisor.cs")]
    [InlineData("satellites/Nx.Connector.Messenger/Runtime/MessengerConnectorSupervisor.cs")]
    public void ConnectorSupervisors_ReadAccountsThroughTheSharedSnapshotReader(string path)
    {
        string text = Read(path);

        Assert.Contains("AccountSnapshotReader.ReadAsync", text, System.StringComparison.Ordinal);
        Assert.DoesNotContain("GetChannelAccountAsync", text, System.StringComparison.Ordinal);
    }

    [Fact]
    public void AccountSnapshotReader_LivesInTheDependencyFreeRuntimeLibrary()
    {
        string path = Path.Combine(RepositoryLayout.Root, "satellites/Nx.Satellites.Runtime/AccountSnapshotReader.cs");
        Assert.True(File.Exists(path));
        string text = File.ReadAllText(path);

        Assert.DoesNotContain("Nx.Abstractions", text, System.StringComparison.Ordinal);
        Assert.DoesNotContain("Nx.Domain", text, System.StringComparison.Ordinal);
        Assert.DoesNotContain("Nx.Contracts", text, System.StringComparison.Ordinal);
    }
}
