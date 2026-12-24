// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Networking.Protocols;
using Nalix.Codec.Pooling;
using Nalix.Codec.Security.Hashing;
using Nalix.SDK.Options;
using Nx.Application.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Privacy.C2S;
using Nx.Contracts.Identity.Privacy.S2C;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Server.TestDoubles;
using Nx.Socket.Connection;
using Nx.Socket.Identity;
using Xunit;

namespace Nx.Host.Tests;

[Collection("NxHostWebSocket")]
public sealed class PrivacyNoticeWebSocketIntegrationTests : IAsyncLifetime
{
    private const string Password = "Test-Password-123!";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _store = new();
    private string _tempDir = string.Empty;
    private HostRuntime? _runtime;
    private Uri _wsUri = new("ws://127.0.0.1:57311/ws/");
    private string _serverPublicKeyHex = string.Empty;

    private OrganizationId _organizationA;
    private OrganizationId _organizationB;
    private MemberId _memberA;
    private MemberId _adminA;
    private MemberId _adminB;

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nx-host-pn-tests-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);

        ushort port = AllocateFreeTcpPort();
        _wsUri = new Uri($"ws://127.0.0.1:{port}/ws/");
        DateTimeOffset now = _time.GetUtcNow();

        _organizationA = await this.SeedOrganizationAsync("pn-organization-a", now).ConfigureAwait(false);
        _organizationB = await this.SeedOrganizationAsync("pn-organization-b", now).ConfigureAwait(false);
        _memberA = MemberId.NewVersion7();
        _adminA = MemberId.NewVersion7();
        _adminB = MemberId.NewVersion7();
        await this.SeedMemberAsync(_organizationA, _memberA, "member@pn.vn", OrganizationRole.Member, mustChangePassword: false, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_organizationA, _adminA, "admin@pn.vn", OrganizationRole.Admin, mustChangePassword: false, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_organizationB, _adminB, "adminb@pn.vn", OrganizationRole.Admin, mustChangePassword: false, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_organizationA, MemberId.NewVersion7(), "temp@pn.vn", OrganizationRole.Member, mustChangePassword: true, now).ConfigureAwait(false);

        ConnectionAuthThrottle authThrottle = new();
        HostOptions options = new()
        {
            EnvironmentName = "Development",
            WebSocketHost = "127.0.0.1",
            WebSocketPort = port,
            WebSocketPath = "/ws/",
            CertificatePath = Path.Combine(_tempDir, "host.cert"),
            MaxConnections = 128,
        };

        ILogger logger = NullLogger.Instance;
        _runtime = Startup.BuildHost(
            options,
            logger,
            realtime =>
            {
                TestPbkdf2Config.EnsureFastIterations();
                MemberPermissionResolver permissionResolver = new(_store, _store, _store, realtime, _time);
                MemberAccountService members = new(_store, _store, _store, _store, realtime, _time, new InMemoryStorageObjectStore(), new InMemoryPushDeviceRegistry(), _store);
                OrganizationRbacService rbac = new(_store, _store, permissionResolver, realtime, _time);
                IdentitySessionService service = new(
                    _store,
                    _store,
                    _store,
                    authThrottle,
                    permissionResolver,
                    realtime,
                    _time,
                    NullLogger<IdentitySessionService>.Instance,
                    new InMemoryPushDeviceRegistry(),
                    _store);
                return new IdentityServices
                {
                    Sessions = service,
                    Members = members,
                    Rbac = rbac,
                    PermissionResolver = permissionResolver,
                    OnConnectionRemoved = authThrottle.ClearConnection,
                };
            },
            auditLogService: new AuditLogService(_store),
            privacyNoticeService: new PrivacyNoticeService(_store, _time));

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
    public async Task GetStatus_Unauthenticated_ReturnsUnauthorized()
    {
        SocketSession session = this.CreateClient();
        try
        {
            Assert.True((await session.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);

            // An unauthenticated connection is below the handler's GUEST level: the permission/organization-scope
            // middleware denies the call before the handler runs, so no GetPrivacyNoticeStatusReply is ever produced
            // (the handler's own Unauthorized branch is defense in depth).
            using PacketScope<GetPrivacyNoticeStatus> lease = PacketFactory<GetPrivacyNoticeStatus>.Acquire();
            _ = await Assert.ThrowsAnyAsync<Exception>(async () =>
            {
                using GetPrivacyNoticeStatusReply _ = await session
                    .RequestAsync<GetPrivacyNoticeStatusReply>(lease.Value, timeoutMs: 1_500)
                    .ConfigureAwait(true);
            }).ConfigureAwait(true);
        }
        finally
        {
            await session.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task GetStatus_AfterSignIn_ReturnsCurrentVersionOneAndAcknowledgedZero()
    {
        SocketSession session = await this.SignInAsync("pn-organization-a", "member@pn.vn").ConfigureAwait(true);
        await using (session.ConfigureAwait(true))
        {

            using PacketScope<GetPrivacyNoticeStatus> lease = PacketFactory<GetPrivacyNoticeStatus>.Acquire();
            using GetPrivacyNoticeStatusReply reply = await session.RequestAsync<GetPrivacyNoticeStatusReply>(lease.Value).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, reply.Status);
            Assert.Equal(1, reply.CurrentVersion);
            Assert.Equal(0, reply.AcknowledgedVersion);
            Assert.Equal(0L, reply.AcknowledgedAtUnixMs);
        }
    }

    [Fact]
    public async Task Acknowledge_Current_ThenGetStatus_ReturnsAcknowledgedVersionOneAndTimestamp()
    {
        SocketSession session = await this.SignInAsync("pn-organization-a", "member@pn.vn").ConfigureAwait(true);
        await using (session.ConfigureAwait(true))
        {

            Assert.Equal(OpStatus.Ok, await session.Compliance.AcknowledgePrivacyNoticeAsync(1).ConfigureAwait(true));

            PrivacyNoticeStatusSnapshot? status = await session.Compliance.GetPrivacyNoticeStatusAsync().ConfigureAwait(true);
            Assert.NotNull(status);
            Assert.Equal(1, status.CurrentVersion);
            Assert.Equal(1, status.AcknowledgedVersion);
            Assert.Equal(_time.GetUtcNow(), status.AcknowledgedAt);
            Assert.False(status.NeedsAcknowledgement);
        }
    }

    [Fact]
    public async Task Acknowledge_Version99_ReturnsInvalid()
    {
        SocketSession session = await this.SignInAsync("pn-organization-a", "member@pn.vn").ConfigureAwait(true);
        await using (session.ConfigureAwait(true))
        {

            Assert.Equal(OpStatus.Invalid, await session.Compliance.AcknowledgePrivacyNoticeAsync(99).ConfigureAwait(true));
            Assert.Equal(OpStatus.Invalid, await session.Compliance.AcknowledgePrivacyNoticeAsync(0).ConfigureAwait(true));

            PrivacyNoticeStatusSnapshot? status = await session.Compliance.GetPrivacyNoticeStatusAsync().ConfigureAwait(true);
            Assert.Equal(0, status!.AcknowledgedVersion);
        }
    }

    [Fact]
    public async Task GetStatus_MemberWithMustChangePassword_IsRefused()
    {
        SocketSession session = await this.SignInAsync("pn-organization-a", "temp@pn.vn", expectMustChangePassword: true).ConfigureAwait(true);
        await using (session.ConfigureAwait(true))
        {
            RequestRejectedException refused = await Assert.ThrowsAsync<RequestRejectedException>(
                () => session.Compliance.GetPrivacyNoticeStatusAsync()).ConfigureAwait(true);

            Assert.Equal(ProtocolReason.UNAUTHORIZED, refused.Reason);
        }
    }

    [Fact]
    public async Task ListAuditLog_AsOrganizationAdmin_AfterFailedSignIn_ShowsFailedRowWithoutPii()
    {
        await this.FailSignInAsync("pn-organization-a", "member@pn.vn").ConfigureAwait(true);

        SocketSession admin = await this.SignInAsync("pn-organization-a", "admin@pn.vn").ConfigureAwait(true);
        await using (admin.ConfigureAwait(true))
        {
            (OpStatus status, IReadOnlyList<AuditEntrySnapshot> entries, _) = await admin
                .Compliance.ListAuditLogAsync(new AuditLogFilter { Action = AuditAction.PasswordSignInFailed })
                .ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            AuditEntrySnapshot row = Assert.Single(entries);
            Assert.Equal(AuditAction.PasswordSignInFailed, row.Action);
            Assert.Equal(_memberA.Value, row.ActorMemberId);
            Assert.Equal("{\"failure\":3}", row.Detail);
            string serialized = $"{row.Detail}|{row.ActorDisplayName}|{row.TargetDisplayName}";
            Assert.DoesNotContain("member@pn.vn", serialized, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("pn-organization-a", serialized, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(Password, serialized, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ListAuditLog_AsPlainMember_ReturnsForbidden()
    {
        SocketSession member = await this.SignInAsync("pn-organization-a", "member@pn.vn").ConfigureAwait(true);
        await using (member.ConfigureAwait(true))
        {

            (OpStatus status, _, _) = await member.Compliance.ListAuditLogAsync(new AuditLogFilter()).ConfigureAwait(true);

            Assert.Equal(OpStatus.Forbidden, status);
        }
    }

    [Fact]
    public async Task ListAuditLog_OrganizationBAdmin_NeverSeesOrganizationAFailedRows()
    {
        await this.FailSignInAsync("pn-organization-a", "member@pn.vn").ConfigureAwait(true);

        SocketSession adminB = await this.SignInAsync("pn-organization-b", "adminb@pn.vn").ConfigureAwait(true);
        await using (adminB.ConfigureAwait(true))
        {
            (OpStatus status, IReadOnlyList<AuditEntrySnapshot> entries, _) = await adminB
                .Compliance.ListAuditLogAsync(new AuditLogFilter { Action = AuditAction.PasswordSignInFailed })
                .ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            Assert.Empty(entries);
        }
    }

    [Fact]
    public void ProductionComposition_WiresPrivacyNoticeServiceAndSignInAuditWriter()
    {
        // Cheap guard: the real composition root must pass both pieces, or production silently drops the opcodes and failure rows.
        string composition = Path.Combine(FindRepositoryRoot(), "server", "Nx.Host", "Composition");
        string postgresHost = File.ReadAllText(Path.Combine(composition, "PostgresHost.cs"));
        string identityComposition = File.ReadAllText(Path.Combine(composition, "IdentityComposition.cs"));

        Assert.Contains("privacyNoticeService: new PrivacyNoticeService(stores.Identity.PrivacyNotices", postgresHost, StringComparison.Ordinal);
        Assert.Contains("identity.AuditWriter", identityComposition, StringComparison.Ordinal);
    }

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Nx.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new DirectoryNotFoundException("Nx.sln was not found above the test output directory.");
    }

    private async Task FailSignInAsync(string slug, string email)
    {
        SocketSession session = this.CreateClient();
        try
        {
            Assert.True((await session.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            SignInWithPasswordOutcome outcome = await session
                .DeviceSessions.SignInWithPasswordAsync(slug, email, "Wrong-Password-999!", Guid.NewGuid(), "Desktop")
                .ConfigureAwait(true);
            Assert.NotEqual(OpStatus.Ok, outcome.Status);
        }
        finally
        {
            await session.DisposeAsync().ConfigureAwait(true);
        }
    }

    private async Task<SocketSession> SignInAsync(string slug, string email, bool expectMustChangePassword = false)
    {
        SocketSession session = this.CreateClient();
        Assert.True((await session.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
        SignInWithPasswordOutcome outcome = await session
            .DeviceSessions.SignInWithPasswordAsync(slug, email, Password, Guid.NewGuid(), "Desktop")
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, outcome.Status);
        Assert.Equal(expectMustChangePassword, outcome.MustChangePassword);
        return session;
    }

    private SocketSession CreateClient()
        => new(new SocketSessionOptions
        {
            WebSocketUri = _wsUri,
            ServerPublicKeyHex = _serverPublicKeyHex,
            Platform = ClientPlatform.Windows,
            Build = "test-pn",
        });

    private async Task<OrganizationId> SeedOrganizationAsync(string slug, DateTimeOffset now)
    {
        OrganizationId id = OrganizationId.NewVersion7();
        await _store.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = id,
            Slug = slug,
            Name = slug,
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).ConfigureAwait(false);
        await _store.EnsureSystemRolesSeededAsync(id, SystemRoleCatalog.CreateSystemRoles(id, now)).ConfigureAwait(false);
        return id;
    }

    private async Task SeedMemberAsync(
        OrganizationId organization,
        MemberId memberId,
        string email,
        OrganizationRole role,
        bool mustChangePassword,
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
        IReadOnlyList<OrganizationRoleDefinition> roles = await _store.ListOrganizationRolesAsync(organization).ConfigureAwait(false);
        RoleId roleId = default;
        for (int i = 0; i < roles.Count; i++)
        {
            if (string.Equals(roles[i].Slug, roleSlug, StringComparison.Ordinal))
            {
                roleId = roles[i].Id;
                break;
            }
        }

        await _store.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
                Id = memberId,
                DisplayName = email.Split('@')[0],
                EmailNormalized = email,
                Role = role,
                Status = MemberStatus.Active,
                PasswordHash = Pbkdf2.Encoded.Hash(Password),
                MustChangePassword = mustChangePassword,
                CreatedAt = now,
            },
            [new MemberRoleAssignment(roleId, null)],
            new AuditLogEntry
            {
                OrganizationId = organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = memberId,
                TargetMemberId = memberId,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = now,
            }).ConfigureAwait(false);
    }

    private static ushort AllocateFreeTcpPort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        ushort port = (ushort)((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
