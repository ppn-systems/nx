// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nalix.Codec.Extensions;
using Nalix.Codec.Pooling;
using Nalix.Codec.Security.Hashing;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.Roles;
using Nx.Application.Identity.Sessions;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Identity.Sessions.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Security;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Host.Tests.Fixtures;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Nx.Socket.Connection;
using Nx.Socket.Identity.Sessions;
using Xunit;

namespace Nx.Host.Tests.Sessions;

[Collection("NxHostWebSocket")]
public sealed partial class IdentityWebSocketIntegrationTests : IAsyncLifetime
{
    private const ushort ProtectedRoomOpCode = 0xF100;
    private const ushort ProtectedRoomReplyOpCode = 0xF101;
    private const ushort ProtectedAdminOpCode = 0xF102;
    private const ushort FaultTriggerOpCode = 0xF104;

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _store = new();
    private string _tempDir = string.Empty;
    private HostRuntime? _runtime;
    private Uri _wsUri = new("ws://127.0.0.1:57310/ws/");
    private string _serverPublicKeyHex = string.Empty;

    private OrganizationId _organizationId;
    private MemberId _memberId;
    private MemberId _guestId;
    private MemberId _adminId;

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nx-host-id-tests-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);


        _organizationId = OrganizationId.NewVersion7();
        _memberId = MemberId.NewVersion7();
        _guestId = MemberId.NewVersion7();
        _adminId = MemberId.NewVersion7();
        DateTimeOffset now = _time.GetUtcNow();

        await _store.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = _organizationId,
            Slug = "ws-organization",
            Name = "WS Organization",
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).ConfigureAwait(false);

        await _store.EnsureSystemRolesSeededAsync(
            _organizationId,
            SystemRoleCatalog.CreateSystemRoles(_organizationId, now)).ConfigureAwait(false);

        await this.SeedMemberAsync(_memberId, "member@ws.vn", "Member", OrganizationRole.Member, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_guestId, "guest@ws.vn", "Guest", OrganizationRole.Guest, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_adminId, "admin@ws.vn", "Admin", OrganizationRole.Admin, now).ConfigureAwait(false);

        ConnectionAuthThrottle authThrottle = new();

        HostOptions Options(ushort port) => new()
        {
            EnvironmentName = "Development",
            WebSocketHost = "127.0.0.1",
            WebSocketPort = port,
            WebSocketPath = "/ws/",
            CertificatePath = Path.Combine(_tempDir, "host.cert"),
            MaxConnections = 128,
        };

        ILogger logger = NullLogger.Instance;
        (_runtime, _wsUri) = await TestHost.StartAsync(port => TestHost.Build(
            Options(port),
            logger,
            realtime =>
            {
                TestPbkdf2Config.EnsureFastIterations();
                MemberPermissionResolver permissionResolver = new(_store, _store, _store, realtime.Publisher, _time);
                MemberAccountService members = new(_store, _store, _store, _store, realtime.Publisher, _time, new InMemoryStorageObjectStore(), new InMemoryPushDeviceRegistry(), _store);
                OrganizationRbacService rbac = new(_store, _store, permissionResolver, realtime.Publisher, _time);
                IdentitySessionService service = new(
                    _store,
                    _store,
                    _store,
                    authThrottle,
                    permissionResolver,
                    realtime.Publisher,
                    _time,
                    NullLogger<IdentitySessionService>.Instance,
                    new InMemoryPushDeviceRegistry(),
                    _store);

                return new HostServices
                {
                    Identity = new IdentityServices
                    {
                        Sessions = service,
                        Members = members,
                        Rbac = rbac,
                        PermissionResolver = permissionResolver,
                        OnConnectionRemoved = authThrottle.ClearConnection,
                    },
                };
            },
            handlers: b => _ = b.MapHandlers(static () => new TestProtectedHandlers()))).ConfigureAwait(false);

        _serverPublicKeyHex = Startup.GetServerPublicKeyHex();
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
                // Ignore temp cleanup races on Windows.
            }
        }
    }

    [Fact]
    public async Task SignInAndReconnectSessionRotation_AndMiddlewareGates_WorkEndToEnd()
    {
        Guid deviceId = Guid.NewGuid();
        string sessionToken;

        SocketSession session1 = this.CreateClient();
        try
        {
            WireHelloOutcome hello = await session1.ConnectAndNegotiateAsync().ConfigureAwait(true);
            Assert.True(hello.IsOk);

            // Unauthenticated connection calling [PacketPermission(PermissionLevel.USER)] is denied by PermissionMiddleware.
            using PacketScope<TestRoomEchoRequest> unauthReq = PacketFactory<TestRoomEchoRequest>.Acquire();
            unauthReq.Value.Tag = "hi";
            _ = await Assert.ThrowsAnyAsync<Exception>(async () =>
            {
                using TestRoomEchoReply _ = await session1
                    .RequestAsync<TestRoomEchoReply>(unauthReq.Value, timeoutMs: 1_500)
                    .ConfigureAwait(true);
            }).ConfigureAwait(true);

            SignInWithPasswordOutcome complete = await session1.DeviceSessions.SignInWithPasswordAsync(
                "ws-organization",
                "member@ws.vn",
                "Test-Password-123!",
                deviceId,
                "Desktop").ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, complete.Status);
            Assert.True(session1.IsAuthenticated);
            Assert.Equal(_organizationId.Value, complete.OrganizationId);
            Assert.Equal(_memberId.Value, complete.MemberId);
            sessionToken = complete.SessionToken;
        }
        finally
        {
            await session1.DisposeAsync().ConfigureAwait(true);
        }

        // Reconnect on fresh WebSocket, run WireHello, then AuthenticateSession -> rotates token and unlocks handlers.
        SocketSession session2 = this.CreateClient();
        try
        {
            Assert.True((await session2.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);

            SessionAuthOutcome auth = await session2.DeviceSessions.AuthenticateSessionAsync(sessionToken, deviceId).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, auth.Status);
            Assert.True(session2.IsAuthenticated);
            Assert.NotEqual(sessionToken, auth.RotatedSessionToken);

            // Authenticated member succeeds on RoomPost.
            using PacketScope<TestRoomEchoRequest> echoReq = PacketFactory<TestRoomEchoRequest>.Acquire();
            echoReq.Value.Tag = "xin chao";
            using TestRoomEchoReply echoReply = await session2.RequestAsync<TestRoomEchoReply>(echoReq.Value).ConfigureAwait(true);
            Assert.Equal("xin chao", echoReply.Tag);

            // Regular member calling [NxRequire(MemberManage)] gets OpStatus.Forbidden.
            using PacketScope<TestAdminOnlyRequest> adminReq = PacketFactory<TestAdminOnlyRequest>.Acquire();
            using MutationResult forbidden = await session2.RequestAsync<MutationResult>(adminReq.Value).ConfigureAwait(true);
            Assert.Equal(OpStatus.Forbidden, forbidden.Status);

            // Unhandled handler exception does not tear down the connection; subsequent requests succeed.
            using PacketScope<TestFaultRequest> faultReq = PacketFactory<TestFaultRequest>.Acquire();
            _ = await Assert.ThrowsAnyAsync<Exception>(async () =>
            {
                using MutationResult _ = await session2
                    .RequestAsync<MutationResult>(faultReq.Value, timeoutMs: 1_000)
                    .ConfigureAwait(true);
            }).ConfigureAwait(true);

            using PacketScope<TestRoomEchoRequest> stillAliveReq = PacketFactory<TestRoomEchoRequest>.Acquire();
            stillAliveReq.Value.Tag = "still alive";
            using TestRoomEchoReply stillAliveReply = await session2.RequestAsync<TestRoomEchoReply>(stillAliveReq.Value).ConfigureAwait(true);
            Assert.Equal("still alive", stillAliveReply.Tag);
        }
        finally
        {
            await session2.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task AdminRevokeDeviceSession_SendsSessionRevokedPushAndDisconnectsTarget()
    {
        SocketSession target = this.CreateClient();
        SocketSession admin = this.CreateClient();
        try
        {
            Assert.True((await target.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            SignInWithPasswordOutcome targetComplete = await target.DeviceSessions.SignInWithPasswordAsync(
                "ws-organization",
                "member@ws.vn",
                "Test-Password-123!",
                Guid.NewGuid(),
                "Target").ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, targetComplete.Status);

            TaskCompletionSource<(Guid SessionId, SessionRevokeReason Reason)> revokedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable sub = target.Subscribe<SessionRevokedEvent>(pkt => _ = revokedTcs.TrySetResult((pkt.DeviceSessionId, pkt.Reason)));

            Assert.True((await admin.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            SignInWithPasswordOutcome adminComplete = await admin.DeviceSessions.SignInWithPasswordAsync(
                "ws-organization",
                "admin@ws.vn",
                "Test-Password-123!",
                Guid.NewGuid(),
                "Admin").ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, adminComplete.Status);

            OpStatus revokeStatus = await admin
                .DeviceSessions.RevokeDeviceSessionAsync(targetComplete.MemberId, targetComplete.DeviceSessionId)
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, revokeStatus);

            (Guid pushedSessionId, SessionRevokeReason pushedReason) = await revokedTcs.Task
                .WaitAsync(TimeSpan.FromSeconds(5))
                .ConfigureAwait(true);
            Assert.Equal(targetComplete.DeviceSessionId, pushedSessionId);
            Assert.Equal(SessionRevokeReason.AdminRevoked, pushedReason);
        }
        finally
        {
            await target.DisposeAsync().ConfigureAwait(true);
            await admin.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SignOut_LeavesTheSessionUnauthenticated()
    {
        SocketSession session = this.CreateClient();
        try
        {
            Assert.True((await session.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            SignInWithPasswordOutcome signedIn = await session.DeviceSessions.SignInWithPasswordAsync(
                "ws-organization",
                "member@ws.vn",
                "Test-Password-123!",
                Guid.CreateVersion7(),
                "Device").ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, signedIn.Status);
            Assert.True(session.IsAuthenticated);

            try
            {
                _ = await session.DeviceSessions.SignOutSessionAsync().ConfigureAwait(true);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // The server disconnects the signed-out session, which can race the reply.
            }

            Assert.True(SpinWait.SpinUntil(() => !session.IsAuthenticated, TimeSpan.FromSeconds(5)));
        }
        finally
        {
            await session.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ReconnectOnSameSocketSession_ReauthenticatesAndKeepsPushSubscriptions()
    {
        SocketSession target = this.CreateClient();
        SocketSession admin = this.CreateClient();
        try
        {
            Guid deviceId = Guid.CreateVersion7();
            Assert.True((await target.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            SignInWithPasswordOutcome targetComplete = await target.DeviceSessions.SignInWithPasswordAsync(
                "ws-organization",
                "member@ws.vn",
                "Test-Password-123!",
                deviceId,
                "Target").ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, targetComplete.Status);
            Assert.True(target.IsAuthenticated);
            string firstToken = targetComplete.SessionToken;
            Assert.False(string.IsNullOrEmpty(firstToken));

            // The subscription is made before the drop and must survive the reconnect on the same instance.
            TaskCompletionSource<SessionRevokeReason> revokedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable sub = target.DeviceSessions.SubscribeSessionRevoked(reason => _ = revokedTcs.TrySetResult(reason));

            await target.DropConnectionAsync().ConfigureAwait(true);
            Assert.False(target.IsNegotiated);
            Assert.False(target.IsAuthenticated);

            Assert.True((await target.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            Assert.False(target.IsAuthenticated);
            SessionAuthOutcome resumed = await target.DeviceSessions.AuthenticateSessionAsync(firstToken, deviceId).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, resumed.Status);
            Assert.True(target.IsAuthenticated);
            Assert.False(string.IsNullOrEmpty(resumed.RotatedSessionToken));
            Assert.NotEqual(firstToken, resumed.RotatedSessionToken);

            Assert.True((await admin.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            SignInWithPasswordOutcome adminComplete = await admin.DeviceSessions.SignInWithPasswordAsync(
                "ws-organization",
                "admin@ws.vn",
                "Test-Password-123!",
                Guid.CreateVersion7(),
                "Admin").ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, adminComplete.Status);

            OpStatus revokeStatus = await admin
                .DeviceSessions.RevokeDeviceSessionAsync(targetComplete.MemberId, targetComplete.DeviceSessionId)
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, revokeStatus);

            SessionRevokeReason reason = await revokedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            Assert.Equal(SessionRevokeReason.AdminRevoked, reason);
        }
        finally
        {
            await target.DisposeAsync().ConfigureAwait(true);
            await admin.DisposeAsync().ConfigureAwait(true);
        }
    }

    private SocketSession CreateClient()
        => new(new SocketSessionOptions
        {
            WebSocketUri = _wsUri,
            ServerPublicKeyHex = _serverPublicKeyHex,
            Platform = ClientPlatform.Windows,
            Build = "test-id",
        });

    private async Task SeedMemberAsync(
        MemberId memberId,
        string email,
        string displayName,
        OrganizationRole role,
        DateTimeOffset now)
    {
        string roleSlug = role switch
        {
            OrganizationRole.Owner => SystemRoleCatalog.OwnerSlug,
            OrganizationRole.Admin => SystemRoleCatalog.AdminSlug,
            OrganizationRole.Member => SystemRoleCatalog.MemberSlug,
            OrganizationRole.Guest => SystemRoleCatalog.GuestSlug,
            _ => SystemRoleCatalog.GuestSlug,
        };
        IReadOnlyList<OrganizationRoleDefinition> roles = await _store.ListOrganizationRolesAsync(_organizationId).ConfigureAwait(false);
        RoleId roleId = default;
        for (int i = 0; i < roles.Count; i++)
        {
            if (string.Equals(roles[i].Slug, roleSlug, StringComparison.Ordinal))
            {
                roleId = roles[i].Id;
                break;
            }
        }

        string passwordHash = Pbkdf2.Encoded.Hash("Test-Password-123!");
        await _store.CreateProvisionedMemberAsync(
            _organizationId,
            new MemberRecord
            {
                OrganizationId = _organizationId,
                Id = memberId,
                DisplayName = displayName,
                EmailNormalized = email,
                Role = role,
                Status = MemberStatus.Active,
                PasswordHash = passwordHash,
                CreatedAt = now,
            },
            [new MemberRoleAssignment(roleId, null)],
            new AuditLogEntry
            {
                OrganizationId = _organizationId,
                Id = Guid.CreateVersion7(),
                ActorMemberId = memberId,
                TargetMemberId = memberId,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = now,
            }).ConfigureAwait(false);
    }

    [Packet]
    [GenerateFormatter]
    [SerializePackable(SerializeLayout.Explicit)]
    public sealed partial class TestRoomEchoRequest : PacketBase<TestRoomEchoRequest>, IPacketStaticOpcode
    {
        public static ushort StaticOpCode => ProtectedRoomOpCode;

        [SerializeOrder(0)]
        public string Tag { get; set; } = string.Empty;
    }

    [Packet]
    [GenerateFormatter]
    [SerializePackable(SerializeLayout.Explicit)]
    public sealed partial class TestRoomEchoReply : PacketBase<TestRoomEchoReply>, IPacketStaticOpcode
    {
        public static ushort StaticOpCode => ProtectedRoomReplyOpCode;

        [SerializeOrder(0)]
        public string Tag { get; set; } = string.Empty;
    }

    [Packet]
    [GenerateFormatter]
    [SerializePackable(SerializeLayout.Explicit)]
    public sealed partial class TestAdminOnlyRequest : PacketBase<TestAdminOnlyRequest>, IPacketStaticOpcode
    {
        public static ushort StaticOpCode => ProtectedAdminOpCode;
    }

    [Packet]
    [GenerateFormatter]
    [SerializePackable(SerializeLayout.Explicit)]
    public sealed partial class TestFaultRequest : PacketBase<TestFaultRequest>, IPacketStaticOpcode
    {
        public static ushort StaticOpCode => FaultTriggerOpCode;
    }

    [PacketHandler("Nx.Host.Tests.Protected")]
    public sealed class TestProtectedHandlers
    {
        [PacketOpcode(ProtectedRoomOpCode)]
        [PacketPermission(PermissionLevel.USER)]
        [PacketEncryption(true)]
        [RequirePermission(Permissions.ChatMessagePost)]
        public static ValueTask HandleEchoAsync(IPacketContext<TestRoomEchoRequest> context)
        {
            ArgumentNullException.ThrowIfNull(context);
            IPacketSender sender = context.Sender;
            CancellationToken ct = context.CancellationToken;
            string tag = context.Packet.Tag;

            PacketScope<TestRoomEchoReply> lease = PacketFactory<TestRoomEchoReply>.Acquire();
            try
            {
                lease.Value.Tag = tag;
                return sender.ReplyAsync(lease.Value, ct).DisposeOnCompletionAsync(lease);
            }
            catch
            {
                lease.Dispose();
                throw;
            }
        }

        [PacketOpcode(ProtectedAdminOpCode)]
        [PacketPermission(PermissionLevel.USER)]
        [PacketEncryption(true)]
        [RequirePermission(Permissions.OrganizationMemberCreate)]
        public static ValueTask HandleAdminOnlyAsync(IPacketContext<TestAdminOnlyRequest> context)
        {
            ArgumentNullException.ThrowIfNull(context);
            return ValueTask.CompletedTask;
        }

        [PacketOpcode(FaultTriggerOpCode)]
        [PacketPermission(PermissionLevel.USER)]
        [PacketEncryption(true)]
        public static ValueTask HandleFaultAsync(IPacketContext<TestFaultRequest> context)
        {
            ArgumentNullException.ThrowIfNull(context);
            throw new InvalidOperationException("Simulated unhandled handler exception.");
        }
    }
}
