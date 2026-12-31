// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading.Tasks;
using Nx.Contracts.Common.Server;
using Nx.Socket.Trust;
using Xunit;

namespace Nx.Socket.Tests.Trust;

public sealed class ServerProbeClientTests
{
    [Fact]
    public async Task ProbeAsync_EmptyEndpoint_ReturnsInvalidEndpoint()
    {
        ServerProbeOutcome outcome = await ServerProbeClient.ProbeAsync("   ").ConfigureAwait(true);

        Assert.Equal(ServerProbeStatus.InvalidEndpoint, outcome.Status);
    }

    [Fact]
    public async Task ProbeAsync_RemoteInsecureWs_ReturnsTlsRequired()
    {
        ServerProbeOutcome outcome = await ServerProbeClient.ProbeAsync("ws://chat.example.com/ws/").ConfigureAwait(true);

        Assert.Equal(ServerProbeStatus.TlsRequired, outcome.Status);
    }
}
