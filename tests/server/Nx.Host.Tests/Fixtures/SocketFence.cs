// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Common.Wire.C2S;
using Nx.Contracts.Common.Wire.S2C;
using Nx.Socket.Connection;
using Xunit;

namespace Nx.Host.Tests.Fixtures;

/// <summary>Positive control for "nothing arrives" checks.</summary>
internal static class SocketFence
{
    /// <summary>
    /// Sends a second <see cref="WireHello"/> and awaits its reply. The reply follows every push the host has
    /// already written to this connection, so those pushes have been dispatched when this returns.
    /// </summary>
    public static async Task PassAsync(SocketSession session)
    {
        using WireHello hello = new() { ProtocolVersion = WireProtocol.Version, Platform = ClientPlatform.Windows, Build = "fence" };
        using WireHelloReply reply = await session.RequestAsync<WireHelloReply>(hello).ConfigureAwait(false);
        Assert.Equal(WireHelloStatus.AlreadyNegotiated, reply.Status);
    }
}
