// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Protocols;
using Nalix.SDK.Options;
using Nx.Contracts.Common;
using Nx.Socket.Connection;
using Nx.Socket.Identity.Members;
using Xunit;

namespace Nx.Socket.Tests.Connection;

public sealed class RequestRefusalTests
{
    [Theory]
    [InlineData(ProtocolReason.RATE_LIMITED, OpStatus.RateLimited)]
    [InlineData(ProtocolReason.FORBIDDEN, OpStatus.Forbidden)]
    [InlineData(ProtocolReason.UNAUTHENTICATED, OpStatus.Unauthorized)]
    [InlineData(ProtocolReason.TOKEN_REVOKED, OpStatus.Unauthorized)]
    public async Task ARefusal_IsAnswered_AsItsStatus(ProtocolReason reason, OpStatus expected)
    {
        OpStatus answer = await RequestRefusal
            .AsAnswerAsync(() => Task.FromException<OpStatus>(Rejected(reason)), static status => status)
            .ConfigureAwait(true);

        Assert.Equal(expected, answer);
    }

    // A server that is busy has not refused: the caller must not read it as an answer.
    [Fact]
    public async Task ABusyServer_StillThrows()
        => _ = await Assert.ThrowsAsync<RequestRejectedException>(
            () => RequestRefusal.AsAnswerAsync(
                static () => Task.FromException<OpStatus>(Rejected(ProtocolReason.SERVICE_UNAVAILABLE)),
                static status => status)).ConfigureAwait(true);

    [Fact]
    public async Task NoAnswerAtAll_StillThrows()
        => _ = await Assert.ThrowsAsync<TimeoutException>(
            () => RequestRefusal.AsAnswerAsync(
                static () => Task.FromException<OpStatus>(new TimeoutException()),
                static status => status)).ConfigureAwait(true);

    // A client that answers with a status must not swallow the signal that feeds the rate-limit banner.
    [Fact]
    public async Task ARateLimitedPasswordChange_IsAStatus_AndStillRaisesTheSignal()
    {
        SocketSession session = new(new SocketSessionOptions
        {
            WebSocketUri = new Uri("wss://nx.example.test/ws/"),
            ServerPublicKeyHex = new string('a', 64),
            RequestOptionsObserver = static _ => throw Rejected(ProtocolReason.RATE_LIMITED),
        });
        await using (session.ConfigureAwait(true))
        {
            int signals = 0;
            session.RateLimitRejected += () => signals++;

            PasswordWriteSnapshot reply = await session.DeviceSessions.ChangeOwnPasswordAsync("old", "new").ConfigureAwait(true);

            Assert.Equal((OpStatus.RateLimited, 1), (reply.Status, signals));
        }
    }

    private static RequestRejectedException Rejected(ProtocolReason reason)
        => new(reason, ProtocolAdvice.RETRY, 0x2010, 7, TimeSpan.FromSeconds(1), 3);
}
