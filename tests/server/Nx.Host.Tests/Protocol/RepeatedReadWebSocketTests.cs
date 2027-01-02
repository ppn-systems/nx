// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nalix.Codec.Extensions;
using Nalix.Codec.Pooling;
using Nx.Contracts.Chat;
using Nx.Contracts.Chat.Oversee.C2S;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Chat.Rooms.C2S;
using Nx.Contracts.Chat.Rooms.S2C;
using Nx.Contracts.Common;
using Nx.Host.Configuration;
using Nx.Host.Tests.Fixtures;
using Nx.Socket.Chat.Rooms;
using Nx.Socket.Connection;
using Xunit;

namespace Nx.Host.Tests.Protocol;

/// <summary>
/// What a server sees of a read whose first answer does not come in time: one that writes nothing is sent again and its
/// caller gets the answer, one that the server audits is sent once and its caller gets the error.
/// </summary>
[Collection("NxHostWebSocket")]
public sealed class RepeatedReadWebSocketTests : IAsyncLifetime
{
    private static readonly Guid s_memberId = Guid.CreateVersion7();

    private readonly SilentOnceHandlers _handlers = new();
    private string _tempDir = string.Empty;
    private HostRuntime? _runtime;
    private Uri _wsUri = new("ws://127.0.0.1/ws/");

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nx-host-repeat-tests-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);

        HostOptions Options(ushort port) => new()
        {
            WebSocketHost = "127.0.0.1",
            WebSocketPort = port,
            WebSocketPath = "/ws/",
            CertificatePath = Path.Combine(_tempDir, "host.cert"),
            MaxConnections = 16,
        };

        (_runtime, _wsUri) = await TestHost.StartAsync(port => Startup.BuildHost(
            Options(port),
            new CapturingLogger(),
            configureExtraHandlers: b => _ = b.MapHandlers(() => _handlers))).ConfigureAwait(false);
    }

    public async Task DisposeAsync()
    {
        if (_runtime is not null)
        {
            await _runtime.Application.DeactivateAsync(CancellationToken.None).ConfigureAwait(false);
            await _runtime.DisposeAsync().ConfigureAwait(false);
        }

        if (!string.IsNullOrEmpty(_tempDir) && Directory.Exists(_tempDir))
        {
            try
            {
                Directory.Delete(_tempDir, recursive: true);
            }
            catch (IOException)
            {
                // Ignore temp cleanup races.
            }
        }
    }

    [Fact]
    public async Task ListOfMembers_WhoseFirstRequestGetsNoAnswer_IsAskedAgainAndArrives()
    {
        SocketSession session = await this.ConnectAsync().ConfigureAwait(true);
        await using (session.ConfigureAwait(true))
        {
            (OpStatus status, System.Collections.Generic.IReadOnlyList<RoomMemberSnapshot> members) = await session.Rooms.ListRoomMembersAsync(Guid.CreateVersion7()).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            Assert.Equal(s_memberId, Assert.Single(members).MemberId);
            Assert.Equal(2, _handlers.MemberRequests);
        }
    }

    [Fact]
    public async Task AuditedRead_WhoseRequestGetsNoAnswer_FailsAndIsSentOnce()
    {
        SocketSession session = await this.ConnectAsync().ConfigureAwait(true);
        await using (session.ConfigureAwait(true))
        {
            _ = await Assert.ThrowsAsync<TimeoutException>(() => session.Oversee.ReadOverseeRoomHistoryAsync(Guid.CreateVersion7(), 0)).ConfigureAwait(true);

            // A repeat would have gone out before the caller heard anything.
            Assert.Equal(1, _handlers.HistoryRequests);
        }
    }

    private async Task<SocketSession> ConnectAsync()
    {
        SocketSession session = new(new SocketSessionOptions { WebSocketUri = _wsUri, ServerPublicKeyHex = Startup.GetServerPublicKeyHex() });
        Assert.True((await session.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
        return session;
    }

    [PacketHandler("Nx.Tests.RepeatedRead")]
    public sealed class SilentOnceHandlers
    {
        private int _memberRequests;
        private int _historyRequests;

        public int MemberRequests => Volatile.Read(ref _memberRequests);

        public int HistoryRequests => Volatile.Read(ref _historyRequests);

        [PacketOpcode(ChatOpCode.ListRoomMembers)]
        [PacketPermission(PermissionLevel.NONE)]
        [PacketEncryption(true)]
        public ValueTask HandleListRoomMembersAsync(IPacketContext<ListRoomMembers> context)
        {
            ArgumentNullException.ThrowIfNull(context);
            if (Interlocked.Increment(ref _memberRequests) == 1)
            {
                return ValueTask.CompletedTask;
            }

            return AnswerAsync(context);
        }

        [PacketOpcode(ChatOpCode.ReadOverseeRoomHistory)]
        [PacketPermission(PermissionLevel.NONE)]
        [PacketEncryption(true)]
        public ValueTask HandleReadOverseeRoomHistoryAsync(IPacketContext<ReadOverseeRoomHistory> context)
        {
            ArgumentNullException.ThrowIfNull(context);
            _ = Interlocked.Increment(ref _historyRequests);
            return ValueTask.CompletedTask;
        }

        private static ValueTask AnswerAsync(IPacketContext<ListRoomMembers> context)
        {
            PacketScope<ListRoomMembersReply> lease = PacketFactory<ListRoomMembersReply>.Acquire();
            lease.Value.Status = OpStatus.Ok;
            lease.Value.Members = [new RoomMemberWire { MemberId = s_memberId }];
            return context.Sender.ReplyAsync(lease.Value).DisposeOnCompletionAsync(lease);
        }
    }
}
