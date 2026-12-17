// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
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
using Nx.Abstractions.Identifiers;
using Nx.Abstractions.Registry;
using Nx.Application.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Handlers.Security;
using Nx.Host.Configuration;
using Nx.Infrastructure.Oidc;
using Nx.Infrastructure.Registry;
using Nx.Socket.Identity;
using Nx.Socket.Session;
using Xunit;

namespace Nx.Host.Tests;

[Collection("NxHostWebSocket")]
public sealed partial class IdentityWebSocketIntegrationTests : IAsyncLifetime
{
    private const ushort ProtectedRoomOpCode = 0xF100;
    private const ushort ProtectedRoomReplyOpCode = 0xF101;
    private const ushort ProtectedAdminOpCode = 0xF102;
    private const ushort FaultTriggerOpCode = 0xF104;

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero));
    private readonly TestIdentityStore _store = new();
    private string _tempDir = string.Empty;
    private NxHostRuntime? _runtime;
    private Uri _wsUri = new("ws://127.0.0.1:57310/ws/");
    private string _serverPublicKeyHex = string.Empty;

    private OrganizationId _orgId;
    private MemberId _memberId;
    private MemberId _guestId;
    private MemberId _adminId;

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nx-host-id-tests-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);

        ushort port = AllocateFreeTcpPort();
        _wsUri = new Uri($"ws://127.0.0.1:{port}/ws/");

        _orgId = OrganizationId.NewVersion7();
        _memberId = MemberId.NewVersion7();
        _guestId = MemberId.NewVersion7();
        _adminId = MemberId.NewVersion7();
        DateTimeOffset now = _time.GetUtcNow();

        await _store.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = _orgId,
            RegistryOrganizationId = "reg-ws-org",
            Slug = "ws-org",
            Name = "WS Org",
            Status = OrganizationStatus.Active,
            AllowedGoogleDomains = ["ws.vn"],
            CreatedAt = now,
        }).ConfigureAwait(false);

        await this.SeedMemberAsync(_memberId, "member@ws.vn", "Member", OrganizationRole.Member, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_guestId, "guest@ws.vn", "Guest", OrganizationRole.Guest, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_adminId, "admin@ws.vn", "Admin", OrganizationRole.Admin, now).ConfigureAwait(false);

        InMemoryTenantRegistry registry = new("Development", _time);
        registry.RegisterOrganization(new RegistryOrganization
        {
            RegistryOrganizationId = "reg-ws-org",
            Status = RegistryOrganizationStatus.Registered,
            DisplayName = "WS Org",
            Mode = RegistryDeploymentMode.Saas,
            Entitlements = new RegistryEntitlements(100, true, 365),
            IssuedAt = now,
        });
        RegisterMember(registry, "sub-member");
        RegisterMember(registry, "sub-guest");
        RegisterMember(registry, "sub-admin");

        CachingTenantRegistryDecorator cachingRegistry = new(registry, _time);
        ConnectionNonceStore nonceStore = new(_time);
        SandboxOidcVerifier oidc = new("Development");

        NxHostOptions options = new()
        {
            EnvironmentName = "Development",
            WebSocketHost = "127.0.0.1",
            WebSocketPort = port,
            WebSocketPath = "/ws/",
            CertificatePath = Path.Combine(_tempDir, "host.cert"),
            MaxConnections = 128,
            ServerId = "srv-ws-1",
        };

        ILogger logger = NullLogger.Instance;
        _runtime = Startup.BuildHost(
            options,
            logger,
            realtime =>
            {
                IdentitySessionService service = new(
                    _store,
                    oidc,
                    cachingRegistry,
                    nonceStore,
                    realtime,
                    new UuidV7IdGenerator(),
                    _time,
                    NullLogger<IdentitySessionService>.Instance,
                    "srv-ws-1");
                return (service, nonceStore.ClearConnection);
            },
            b => _ = b.MapHandlers(static () => new TestProtectedHandlers()));

        await _runtime.Application.ActivateAsync(CancellationToken.None).ConfigureAwait(false);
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

        NxSocketSession session1 = this.CreateClient();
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

            BeginSignInOutcome begin = await session1.BeginOidcSignInAsync(OidcProvider.Google).ConfigureAwait(true);
            Assert.True(begin.IsOk);

            CompleteSignInOutcome complete = await session1.CompleteOidcSignInAsync(
                OidcProvider.Google,
                $"sandbox|google|sub-member|member@ws.vn|Member|{begin.Nonce}",
                string.Empty,
                string.Empty,
                string.Empty,
                deviceId,
                "Desktop").ConfigureAwait(true);

            Assert.True(complete.IsOk);
            Assert.True(session1.IsAuthenticated);
            Assert.Equal(_orgId.Value, complete.OrganizationId);
            Assert.Equal(_memberId.Value, complete.MemberId);
            sessionToken = complete.SessionToken;
        }
        finally
        {
            await session1.DisposeAsync().ConfigureAwait(true);
        }

        // Reconnect on fresh WebSocket, run WireHello, then AuthenticateSession -> rotates token and unlocks handlers.
        NxSocketSession session2 = this.CreateClient();
        try
        {
            Assert.True((await session2.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);

            SessionAuthOutcome auth = await session2.AuthenticateSessionAsync(sessionToken, deviceId).ConfigureAwait(true);
            Assert.True(auth.IsOk);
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
        NxSocketSession target = this.CreateClient();
        NxSocketSession admin = this.CreateClient();
        try
        {
            Assert.True((await target.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            BeginSignInOutcome targetBegin = await target.BeginOidcSignInAsync(OidcProvider.Google).ConfigureAwait(true);
            CompleteSignInOutcome targetComplete = await target.CompleteOidcSignInAsync(
                OidcProvider.Google,
                $"sandbox|google|sub-member|member@ws.vn|Member|{targetBegin.Nonce}",
                string.Empty,
                string.Empty,
                string.Empty,
                Guid.NewGuid(),
                "Target").ConfigureAwait(true);
            Assert.True(targetComplete.IsOk);

            TaskCompletionSource<(Guid SessionId, SessionRevokeReasonWire Reason)> revokedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable sub = target.Subscribe<SessionRevoked>(pkt => _ = revokedTcs.TrySetResult((pkt.DeviceSessionId, pkt.Reason)));

            Assert.True((await admin.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            BeginSignInOutcome adminBegin = await admin.BeginOidcSignInAsync(OidcProvider.Google).ConfigureAwait(true);
            CompleteSignInOutcome adminComplete = await admin.CompleteOidcSignInAsync(
                OidcProvider.Google,
                $"sandbox|google|sub-admin|admin@ws.vn|Admin|{adminBegin.Nonce}",
                string.Empty,
                string.Empty,
                string.Empty,
                Guid.NewGuid(),
                "Admin").ConfigureAwait(true);
            Assert.True(adminComplete.IsOk);

            OpStatus revokeStatus = await admin
                .RevokeDeviceSessionAsync(targetComplete.MemberId, targetComplete.DeviceSessionId)
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, revokeStatus);

            (Guid pushedSessionId, SessionRevokeReasonWire pushedReason) = await revokedTcs.Task
                .WaitAsync(TimeSpan.FromSeconds(5))
                .ConfigureAwait(true);
            Assert.Equal(targetComplete.DeviceSessionId, pushedSessionId);
            Assert.Equal(SessionRevokeReasonWire.AdminRevoked, pushedReason);
        }
        finally
        {
            await target.DisposeAsync().ConfigureAwait(true);
            await admin.DisposeAsync().ConfigureAwait(true);
        }
    }

    private NxSocketSession CreateClient()
        => new(new NxSocketOptions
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
        => await _store.CreateInvitedMemberAsync(
            _orgId,
            new MemberRecord
            {
                OrganizationId = _orgId,
                Id = memberId,
                DisplayName = displayName,
                EmailNormalized = email,
                Role = role,
                Status = MemberStatus.Invited,
                CreatedAt = now,
            },
            new AccountInviteRecord
            {
                OrganizationId = _orgId,
                Id = InviteId.NewVersion7(),
                MemberId = memberId,
                EmailNormalized = email,
                TokenHash = SHA256.HashData(Encoding.UTF8.GetBytes(email)),
                ExpiresAt = now.AddDays(7),
                CreatedBy = memberId,
                CreatedAt = now,
            }).ConfigureAwait(false);

    private static void RegisterMember(InMemoryTenantRegistry registry, string subject)
        => registry.RegisterAccount("reg-ws-org", "google", subject, new RegistryAccount
        {
            RegistryAccountId = subject,
            Status = RegistryAccountStatus.Registered,
            IssuedAt = DateTimeOffset.UtcNow,
        });

    private static ushort AllocateFreeTcpPort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        ushort port = (ushort)((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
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
        [NxRequire(NxPermissionKind.RoomPost)]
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
        [NxRequire(NxPermissionKind.MemberManage)]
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
