// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Exceptions;
using Nx.Socket.Connection;
using Nx.Socket.Trust;
using Xunit;

namespace Nx.Socket.Tests.Connection;

public sealed class SocketSessionUnprovedServerTests
{
    [Fact]
    public async Task ARequestWhileTheHandshakeIsOpen_FailsAtOnce_AndTheServerNeverSeesIt()
    {
        using StalledServer server = new();
        SocketSession session = new(new SocketSessionOptions { WebSocketUri = server.Uri, ServerPublicKeyHex = new string('a', 64) });
        await using ConfiguredAsyncDisposable scope = session.ConfigureAwait(true);
        using CancellationTokenSource stop = new();
        Task connect = session.ConnectAndNegotiateAsync(stop.Token);
        await UntilAsync(() => server.Received == 1).ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<NetworkException>(() => session.Rooms.SyncRoomsAsync()).ConfigureAwait(true);

        // The control for "nothing more arrives": the handshake is still open while we wait.
        await Task.Delay(TimeSpan.FromMilliseconds(500)).ConfigureAwait(true);
        Assert.False(connect.IsCompleted);
        Assert.Equal(1, server.Received);

        await stop.CancelAsync().ConfigureAwait(true);
        _ = await Assert.ThrowsAnyAsync<Exception>(() => connect).ConfigureAwait(true);
    }

    [Fact]
    public async Task AServerThatClosesDuringTheHandshake_FailsTheConnectAtOnce_AndIsNotAKeyMismatch()
    {
        using StalledServer server = new(closeOnFirstMessage: true);
        SocketSession session = new(new SocketSessionOptions { WebSocketUri = server.Uri, ServerPublicKeyHex = new string('a', 64) });
        await using ConfiguredAsyncDisposable scope = session.ConfigureAwait(true);

        // Well under the 30 seconds the client would wait for an answer on a connection it believes open.
        NetworkException thrown = await Assert.ThrowsAsync<NetworkException>(
            () => session.ConnectAndNegotiateAsync().WaitAsync(TimeSpan.FromSeconds(10))).ConfigureAwait(true);

        Assert.Equal(1, server.Received);
        Assert.False(ServerKeyMismatch.IsMatch(thrown), thrown.ToString());
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        while (!condition())
        {
            await Task.Delay(TimeSpan.FromMilliseconds(20), timeout.Token).ConfigureAwait(true);
        }
    }
}
