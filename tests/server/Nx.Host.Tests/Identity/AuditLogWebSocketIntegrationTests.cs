// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Codec.Pooling;
using Nx.Abstractions.Identity.Organizations;
using Nx.Application.Identity;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.Organizations;
using Nx.Application.Identity.Roles;
using Nx.Application.Identity.Sessions;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Audit.C2S;
using Nx.Contracts.Identity.Audit.S2C;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identity.Roles;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Host.Tests.Fixtures;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Nx.Socket.Connection;
using Xunit;

namespace Nx.Host.Tests.Identity;

[Collection("NxHostWebSocket")]
public sealed class AuditLogWebSocketIntegrationTests : IAsyncLifetime
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 15, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _store = new();
    private string _tempDir = string.Empty;
    private HostRuntime? _runtime;
    private Uri _wsUri = new("ws://127.0.0.1:57350/ws/");
    private string _serverPublicKeyHex = string.Empty;

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nx-host-audit-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);


        TestPbkdf2Config.EnsureFastIterations();
        _ = await new ServerBootstrapService(_store, _store, _store, _store, _time).BootstrapAsync(new BootstrapOrganizationCommand
        {
            OrganizationSlug = "audit-organization",
            OrganizationName = "Audit Organization",
            OwnerEmail = "owner@audit.vn",
            OwnerDisplayName = "Audit Owner",
            OwnerPassword = "Owner-Password-123!",
        }).ConfigureAwait(false);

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

        (_runtime, _wsUri) = await TestHost.StartAsync(port => TestHost.Build(
            Options(port),
            NullLogger.Instance,
            realtime =>
            {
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
                IdentityServices identity = new()
                {
                    Sessions = service,
                    Members = members,
                    Rbac = rbac,
                    PermissionResolver = permissionResolver,
                    OnConnectionRemoved = authThrottle.ClearConnection,
                };

                return new HostServices
                {
                    Identity = identity,
                    AuditLog = new AuditLogService(_store),
                };
            })).ConfigureAwait(false);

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
    public async Task ListAuditLog_AsOwner_ReturnsProvisionedMemberEntryWithActorName()
    {
        SocketSession owner = this.CreateClient();
        try
        {
            Assert.True((await owner.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            Nx.Socket.Identity.Sessions.SignInWithPasswordOutcome signIn = await owner
                .DeviceSessions.SignInWithPasswordAsync("audit-organization", "owner@audit.vn", "Owner-Password-123!", Guid.NewGuid(), "Desktop")
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, signIn.Status);

            (OpStatus provStatus, Guid memberGuid, _) = await owner
                .Members.ProvisionMemberAsync("alice@audit.vn", "Alice", "Temp-Password-123!", mustChangePassword: false, roleGrants: [RoleGrantWire.Permanent(SystemRoleCatalog.MemberSlug)])
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, provStatus);

            using PacketScope<ListAuditLog> request = PacketFactory<ListAuditLog>.Acquire();
            request.Value.Actions = [AuditAction.MemberProvisioned];
            request.Value.Limit = 10;
            using ListAuditLogReply reply = await owner.RequestAsync<ListAuditLogReply>(request.Value).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, reply.Status);
            AuditEntryWire entry = Assert.Single(reply.Entries, e => e.TargetId == memberGuid);
            Assert.Equal("Audit Owner", entry.ActorDisplayName);
            Assert.Equal(AuditTargetKind.Member, entry.TargetKind);
            Assert.Equal(AuditAction.MemberProvisioned, entry.Action);
            Assert.Equal("Alice", entry.TargetDisplayName);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ListAuditLog_AsPlainMember_ReturnsForbidden()
    {
        SocketSession owner = this.CreateClient();
        SocketSession member = this.CreateClient();
        try
        {
            Assert.True((await owner.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            _ = await owner
                .DeviceSessions.SignInWithPasswordAsync("audit-organization", "owner@audit.vn", "Owner-Password-123!", Guid.NewGuid(), "Desktop")
                .ConfigureAwait(true);
            (OpStatus provStatus, _, _) = await owner
                .Members.ProvisionMemberAsync("bob@audit.vn", "Bob", "Temp-Password-123!", mustChangePassword: false, roleGrants: [RoleGrantWire.Permanent(SystemRoleCatalog.MemberSlug)])
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, provStatus);

            Assert.True((await member.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            Nx.Socket.Identity.Sessions.SignInWithPasswordOutcome signIn = await member
                .DeviceSessions.SignInWithPasswordAsync("audit-organization", "bob@audit.vn", "Temp-Password-123!", Guid.NewGuid(), "Phone")
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, signIn.Status);

            using PacketScope<ListAuditLog> request = PacketFactory<ListAuditLog>.Acquire();
            request.Value.Limit = 10;
            using ListAuditLogReply reply = await member.RequestAsync<ListAuditLogReply>(request.Value).ConfigureAwait(true);

            Assert.Equal(OpStatus.Forbidden, reply.Status);
            Assert.Empty(reply.Entries);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
            await member.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData(long.MaxValue, 0L)]
    [InlineData(0L, long.MaxValue)]
    [InlineData(-1L, 0L)]
    public async Task ListAuditLog_OutOfRangeTimestamps_ReturnsInvalidWithoutThrowing(long fromUnixMs, long toUnixMs)
    {
        SocketSession owner = this.CreateClient();
        try
        {
            Assert.True((await owner.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            _ = await owner
                .DeviceSessions.SignInWithPasswordAsync("audit-organization", "owner@audit.vn", "Owner-Password-123!", Guid.NewGuid(), "Desktop")
                .ConfigureAwait(true);

            using PacketScope<ListAuditLog> request = PacketFactory<ListAuditLog>.Acquire();
            request.Value.FromUnixMs = fromUnixMs;
            request.Value.ToUnixMs = toUnixMs;
            request.Value.Limit = 10;
            using ListAuditLogReply reply = await owner.RequestAsync<ListAuditLogReply>(request.Value).ConfigureAwait(true);

            Assert.Equal(OpStatus.Invalid, reply.Status);
            Assert.Empty(reply.Entries);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
        }
    }

    private SocketSession CreateClient()
        => new(new SocketSessionOptions
        {
            WebSocketUri = _wsUri,
            ServerPublicKeyHex = _serverPublicKeyHex,
            Platform = ClientPlatform.Windows,
            Build = "test-audit",
        });
}
