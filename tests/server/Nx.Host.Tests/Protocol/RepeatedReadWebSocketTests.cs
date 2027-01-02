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
using Nx.Contracts.Chat.Messages.C2S;
using Nx.Contracts.Chat.Oversee.C2S;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Chat.Rooms.C2S;
using Nx.Contracts.Chat.Rooms.S2C;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Identity.Sessions.C2S;
using Nx.Contracts.Identity.Sessions.S2C;
using Nx.Host.Configuration;
using Nx.Host.Tests.Fixtures;
using Nx.Socket.Chat.Rooms;
using Nx.Socket.Connection;
using Xunit;

namespace Nx.Host.Tests.Protocol;

/// <summary>
/// What a server sees of a read whose first answer does not come in time: one that writes nothing is sent again and its
/// caller gets the answer, one that the server audits is sent once and its caller gets the error. The same holds when the
/// connection closes instead: only a pure read comes once more, on the next one, for the same member.
/// </summary>
[Collection("NxHostWebSocket")]
public sealed partial class RepeatedReadWebSocketTests : IAsyncLifetime
{
    private static readonly Guid s_memberId = Guid.CreateVersion7();

    private readonly ScriptedHandlers _handlers = new();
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
    public sealed class ScriptedHandlers
    {
        private int _memberRequests;
        private int _historyRequests;
        private int _sends;

        public Guid Organization { get; set; } = Guid.CreateVersion7();

        public Guid Member { get; set; } = s_memberId;

        public OpStatus ResumeStatus { get; set; } = OpStatus.Ok;

        public bool MustChangePassword { get; set; }

        /// <summary>Whether the server says that it ended the session before it closes on a member list.</summary>
        public bool Revokes { get; set; }

        /// <summary>
        /// How many member lists the server closes the connection on. With none, the first one gets no answer.
        /// </summary>
        public int? MemberRequestsToClose { get; set; }

        public int MemberRequests
        {
            get => Volatile.Read(ref _memberRequests);
            set => Volatile.Write(ref _memberRequests, value);
        }

        public int HistoryRequests => Volatile.Read(ref _historyRequests);

        public int Sends => Volatile.Read(ref _sends);

        [PacketOpcode(IdentityOpCode.AuthenticateSession)]
        [PacketPermission(PermissionLevel.NONE)]
        [PacketEncryption(true)]
        public ValueTask HandleAuthenticateSessionAsync(IPacketContext<AuthenticateSession> context)
        {
            ArgumentNullException.ThrowIfNull(context);
            PacketScope<AuthenticateSessionReply> lease = PacketFactory<AuthenticateSessionReply>.Acquire();
            lease.Value.Status = this.ResumeStatus;
            lease.Value.MustChangePassword = this.MustChangePassword;
            lease.Value.Principal = this.Principal();
            return context.Sender.ReplyAsync(lease.Value).DisposeOnCompletionAsync(lease);
        }

        [PacketOpcode(IdentityOpCode.SignInWithPassword)]
        [PacketPermission(PermissionLevel.NONE)]
        [PacketEncryption(true)]
        public ValueTask HandleSignInWithPasswordAsync(IPacketContext<SignInWithPassword> context)
        {
            ArgumentNullException.ThrowIfNull(context);
            PacketScope<SignInWithPasswordReply> lease = PacketFactory<SignInWithPasswordReply>.Acquire();
            lease.Value.Status = OpStatus.Ok;
            lease.Value.Principal = this.Principal();
            return context.Sender.ReplyAsync(lease.Value).DisposeOnCompletionAsync(lease);
        }

        [PacketOpcode(ChatOpCode.ListRoomMembers)]
        [PacketPermission(PermissionLevel.NONE)]
        [PacketEncryption(true)]
        public ValueTask HandleListRoomMembersAsync(IPacketContext<ListRoomMembers> context)
        {
            ArgumentNullException.ThrowIfNull(context);
            int request = Interlocked.Increment(ref _memberRequests);
            if (this.MemberRequestsToClose is { } toClose && request <= toClose)
            {
                if (this.Revokes)
                {
                    return RevokeAndCloseAsync(context);
                }

                context.Connection.Disconnect("test: closed before the answer");
                return ValueTask.CompletedTask;
            }

            if (this.MemberRequestsToClose is null && request == 1)
            {
                return ValueTask.CompletedTask;
            }

            PacketScope<ListRoomMembersReply> lease = PacketFactory<ListRoomMembersReply>.Acquire();
            lease.Value.Status = OpStatus.Ok;
            lease.Value.Members = MembersOf(this.Member);
            return context.Sender.ReplyAsync(lease.Value).DisposeOnCompletionAsync(lease);
        }

        [PacketOpcode(ChatOpCode.ReadOverseeRoomHistory)]
        [PacketPermission(PermissionLevel.NONE)]
        [PacketEncryption(true)]
        public ValueTask HandleReadOverseeRoomHistoryAsync(IPacketContext<ReadOverseeRoomHistory> context)
        {
            ArgumentNullException.ThrowIfNull(context);
            _ = Interlocked.Increment(ref _historyRequests);
            if (this.MemberRequestsToClose is not null)
            {
                context.Connection.Disconnect("test: closed before the answer");
            }

            return ValueTask.CompletedTask;
        }

        [PacketOpcode(ChatOpCode.SendMessage)]
        [PacketPermission(PermissionLevel.NONE)]
        [PacketEncryption(true)]
        public ValueTask HandleSendMessageAsync(IPacketContext<SendMessage> context)
        {
            ArgumentNullException.ThrowIfNull(context);
            _ = Interlocked.Increment(ref _sends);
            context.Connection.Disconnect("test: closed before the answer");
            return ValueTask.CompletedTask;
        }

        private static async ValueTask RevokeAndCloseAsync(IPacketContext<ListRoomMembers> context)
        {
            using (PacketScope<SessionRevokedEvent> lease = PacketFactory<SessionRevokedEvent>.Acquire())
            {
                lease.Value.Reason = SessionRevokeReason.AdminRevoked;
                await context.Sender.SendAsync(lease.Value).ConfigureAwait(false);
            }

            context.Connection.Disconnect("test: session revoked");
        }

        private static RoomMemberWire[] MembersOf(Guid member) => [new RoomMemberWire { MemberId = member }];

        private SessionPrincipalWire Principal()
        {
            SessionPrincipalWire principal = SessionPrincipalWire.Create();
            principal.OrganizationId = this.Organization;
            principal.MemberId = this.Member;
            return principal;
        }
    }
}
