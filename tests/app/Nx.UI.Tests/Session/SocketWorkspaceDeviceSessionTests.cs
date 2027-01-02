// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Protocols;
using Nalix.SDK.Options;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Shell.Services.Session;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Sessions;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.Workspace;
using Xunit;

namespace Nx.UI.Tests.Session;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; the session is disposed via await using.")]
public sealed class SocketWorkspaceDeviceSessionTests
{
    private readonly ISocketSession _socket = Substitute.For<ISocketSession>();

    [Fact]
    public async Task ListingAndRevoking_AskForTheCallersOwn_AndMapEveryField()
    {
        Guid id = Guid.CreateVersion7();
        Guid other = Guid.CreateVersion7();
        using CancellationTokenSource caller = new();
        _ = _socket.DeviceSessions.ListMemberDeviceSessionsAsync(Guid.Empty, caller.Token)
            .Returns(Task.FromResult<(OpStatus, IReadOnlyList<DeviceSessionSnapshot>)>(
                (OpStatus.Ok, [new(id, "Máy tính", 1_000, 2_000, true), new(other, "Điện thoại", 3_000, 4_000, false)])));
        _ = _socket.DeviceSessions.RevokeDeviceSessionAsync(Guid.Empty, other, caller.Token).Returns(Task.FromResult(OpStatus.NotFound));
        SocketWorkspaceSession session = new(Account(), _socket);
        await using (session.ConfigureAwait(true))
        {
            (OpStatus status, IReadOnlyList<DeviceSessionItem> rows) = await session.DeviceSessions.ListOwnDeviceSessionsAsync(caller.Token).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            Assert.Equal(
                [
                    new DeviceSessionItem(id, "Máy tính", DateTimeOffset.FromUnixTimeMilliseconds(1_000), DateTimeOffset.FromUnixTimeMilliseconds(2_000), true),
                    new DeviceSessionItem(other, "Điện thoại", DateTimeOffset.FromUnixTimeMilliseconds(3_000), DateTimeOffset.FromUnixTimeMilliseconds(4_000), false),
                ],
                rows);
            Assert.Equal(OpStatus.NotFound, await session.DeviceSessions.RevokeOwnDeviceSessionAsync(other, caller.Token).ConfigureAwait(true));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OfflineAndRefused_AreAStatus_NotAnException(bool offline)
    {
        Exception failure = offline ? new InvalidOperationException("not connected") : new TimeoutException();
        _ = _socket.DeviceSessions.ListMemberDeviceSessionsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException<(OpStatus, IReadOnlyList<DeviceSessionSnapshot>)>(failure));
        _ = _socket.DeviceSessions.RevokeDeviceSessionAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException<OpStatus>(failure));
        SocketWorkspaceSession session = new(Account(), _socket);
        await using (session.ConfigureAwait(true))
        {
            (OpStatus status, IReadOnlyList<DeviceSessionItem> rows) = await session.DeviceSessions.ListOwnDeviceSessionsAsync().ConfigureAwait(true);

            Assert.Equal(OpStatus.Unavailable, status);
            Assert.Empty(rows);
            Assert.Equal(OpStatus.Unavailable, await session.DeviceSessions.RevokeOwnDeviceSessionAsync(Guid.CreateVersion7()).ConfigureAwait(true));
        }
    }

    [Theory]
    [InlineData(ProtocolReason.FORBIDDEN, OpStatus.Forbidden)]
    [InlineData(ProtocolReason.RATE_LIMITED, OpStatus.RateLimited)]
    public async Task ARefusal_KeepsItsStatus(ProtocolReason reason, OpStatus expected)
    {
        RequestRejectedException refusal = new(reason, ProtocolAdvice.NONE, 0x1008, 7, TimeSpan.Zero, 0);
        _ = _socket.DeviceSessions.ListMemberDeviceSessionsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException<(OpStatus, IReadOnlyList<DeviceSessionSnapshot>)>(refusal));
        _ = _socket.DeviceSessions.RevokeDeviceSessionAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException<OpStatus>(refusal));
        SocketWorkspaceSession session = new(Account(), _socket);
        await using (session.ConfigureAwait(true))
        {
            (OpStatus status, IReadOnlyList<DeviceSessionItem> rows) = await session.DeviceSessions.ListOwnDeviceSessionsAsync().ConfigureAwait(true);

            Assert.Equal(expected, status);
            Assert.Empty(rows);
            Assert.Equal(expected, await session.DeviceSessions.RevokeOwnDeviceSessionAsync(Guid.CreateVersion7()).ConfigureAwait(true));
        }
    }

    private static ServerAccountDescriptor Account()
        => new()
        {
            ScopeKey = "0123456789abcdef",
            Server = new PinnedServerEndpoint
            {
                HostKey = "chat.example.test:443",
                WebSocketUrl = "wss://chat.example.test/ws/",
                ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
            },
            OrganizationId = Guid.Parse("01930000-0000-7000-8000-000000000001"),
            OrganizationName = "acme",
            OrganizationSlug = "acme",
            MemberId = Guid.Parse("01930000-0000-7000-8000-0000000000b1"),
            DisplayName = "Tôi",
        };
}
