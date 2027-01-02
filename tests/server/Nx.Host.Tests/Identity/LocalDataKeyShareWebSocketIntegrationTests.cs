// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Codec.Security.Hashing;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Sessions;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.Roles;
using Nx.Application.Identity.Sessions;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Identity;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Host.Tests.Fixtures;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Nx.Socket.Connection;
using Nx.Socket.Identity.Sessions;
using Xunit;

namespace Nx.Host.Tests.Identity;

[Collection("NxHostWebSocket")]
public sealed class LocalDataKeyShareWebSocketIntegrationTests : IAsyncLifetime
{
    private const string Password = "Test-Password-123!";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero));
    private readonly EveryLevelLogger _log = new();
    private InMemoryIdentityStore _store = new();
    private ILocalDataKeyShareService? _fake;
    private string _tempDir = string.Empty;
    private HostRuntime? _runtime;
    private Uri _wsUri = new("ws://127.0.0.1:57311/ws/");
    private string _serverPublicKeyHex = string.Empty;

    private OrganizationId _organizationA;
    private OrganizationId _organizationB;
    private MemberId _memberA;
    private MemberId _otherA;
    private MemberId _memberB;

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nx-host-share-tests-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);

        DateTimeOffset now = _time.GetUtcNow();

        _organizationA = await this.SeedOrganizationAsync("share-organization-a", now).ConfigureAwait(false);
        _organizationB = await this.SeedOrganizationAsync("share-organization-b", now).ConfigureAwait(false);
        _memberA = MemberId.NewVersion7();
        _otherA = MemberId.NewVersion7();
        _memberB = MemberId.NewVersion7();
        await this.SeedMemberAsync(_organizationA, _memberA, "member@share.vn", OrganizationRole.Member, mustChangePassword: false, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_organizationA, _otherA, "other@share.vn", OrganizationRole.Member, mustChangePassword: false, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_organizationB, _memberB, "memberb@share.vn", OrganizationRole.Member, mustChangePassword: false, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_organizationA, MemberId.NewVersion7(), "temp@share.vn", OrganizationRole.Member, mustChangePassword: true, now).ConfigureAwait(false);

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

        ILogger logger = _log;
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
                    LocalDataKeyShares = _fake is null ? new LocalDataKeyShareService(_store, _time) : _fake,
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
    public async Task AnActiveMember_GetsOneValue_TheSameAfterSigningInAgainAndOnASecondDevice()
    {
        Guid device = Guid.NewGuid();
        byte[] first = await this.ReadAsync("share-organization-a", "member@share.vn", device).ConfigureAwait(true);
        byte[] again = await this.ReadAsync("share-organization-a", "member@share.vn", device).ConfigureAwait(true);
        byte[] second = await this.ReadAsync("share-organization-a", "member@share.vn", Guid.NewGuid()).ConfigureAwait(true);

        Assert.Equal(32, first.Length);
        Assert.Contains(first, static b => b != 0);
        Assert.Equal(first, again);
        Assert.Equal(first, second);
    }

    [Fact]
    public async Task EveryMember_HasTheirOwnValue_InEitherOrganization()
    {
        byte[] member = await this.ReadAsync("share-organization-a", "member@share.vn", Guid.NewGuid()).ConfigureAwait(true);
        byte[] other = await this.ReadAsync("share-organization-a", "other@share.vn", Guid.NewGuid()).ConfigureAwait(true);
        byte[] elsewhere = await this.ReadAsync("share-organization-b", "memberb@share.vn", Guid.NewGuid()).ConfigureAwait(true);

        Assert.NotEqual(member, other);
        Assert.NotEqual(member, elsewhere);
        Assert.NotEqual(other, elsewhere);
    }

    // No other test notices a missing attribute: a plaintext request would be answered like an encrypted one.
    [Fact]
    public void TheHandler_TakesOnlyEncryptedRequests()
    {
        MethodInfo method = typeof(LocalDataKeyShareHandlers).GetMethod(nameof(LocalDataKeyShareHandlers.HandleGetLocalDataKeyShareAsync))!;

        Assert.True(method.GetCustomAttribute<PacketEncryptionAttribute>()!.IsEncrypted);
    }

    [Fact]
    public async Task BeforeSignIn_ItIsRefused()
    {
        SocketSession session = this.CreateClient();
        await using (session.ConfigureAwait(true))
        {
            Assert.True((await session.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);

            LocalDataKeyShareOutcome outcome = await session.DeviceSessions.GetLocalDataKeyShareAsync().ConfigureAwait(true);

            Assert.Equal(LocalDataKeyShareResult.Refused, outcome.Result);
            Assert.Empty(outcome.KeyShare);
        }
    }

    [Fact]
    public async Task WithAPasswordChangePending_ItIsRefused()
    {
        SocketSession session = await this.SignInAsync("share-organization-a", "temp@share.vn", expectMustChangePassword: true).ConfigureAwait(true);
        await using (session.ConfigureAwait(true))
        {
            LocalDataKeyShareOutcome outcome = await session.DeviceSessions.GetLocalDataKeyShareAsync().ConfigureAwait(true);

            Assert.Equal(LocalDataKeyShareResult.Refused, outcome.Result);
            Assert.Equal(OpStatus.Forbidden, outcome.Status);
            Assert.Empty(outcome.KeyShare);
        }
    }

    // The store is changed behind the server's back, so the connection stays open and remembers a member who may.
    [Fact]
    public async Task LockedWhileTheConnectionIsOpen_ItIsRefused()
    {
        SocketSession session = await this.SignInAsync("share-organization-a", "member@share.vn").ConfigureAwait(true);
        await using (session.ConfigureAwait(true))
        {
            Assert.Equal(LocalDataKeyShareResult.Received, (await session.DeviceSessions.GetLocalDataKeyShareAsync().ConfigureAwait(true)).Result);
            _ = await _store.DisableMemberAsync(
                _organizationA,
                _memberA,
                SessionRevokeReason.AccountDisabled,
                _time.GetUtcNow(),
                this.Audit(_organizationA, _memberA, AuditAction.MemberDisabled)).ConfigureAwait(true);

            LocalDataKeyShareOutcome outcome = await session.DeviceSessions.GetLocalDataKeyShareAsync().ConfigureAwait(true);

            Assert.Equal(LocalDataKeyShareResult.Refused, outcome.Result);
            Assert.Equal(OpStatus.Forbidden, outcome.Status);
            Assert.Empty(outcome.KeyShare);
        }
    }

    [Fact]
    public async Task WithARevokedSession_ItIsRefused()
    {
        SocketSession session = await this.SignInAsync("share-organization-a", "member@share.vn").ConfigureAwait(true);
        await using (session.ConfigureAwait(true))
        {
            Assert.Equal(LocalDataKeyShareResult.Received, (await session.DeviceSessions.GetLocalDataKeyShareAsync().ConfigureAwait(true)).Result);
            _ = await _store.RevokeAllMemberSessionsAsync(
                _organizationA,
                _memberA,
                SessionRevokeReason.AdminRevoked,
                _time.GetUtcNow(),
                this.Audit(_organizationA, _memberA, AuditAction.SessionRevoked)).ConfigureAwait(true);

            LocalDataKeyShareOutcome outcome = await session.DeviceSessions.GetLocalDataKeyShareAsync().ConfigureAwait(true);

            Assert.Equal(LocalDataKeyShareResult.Refused, outcome.Result);
            Assert.Empty(outcome.KeyShare);
        }
    }

    [Fact]
    public async Task NoLogLineOfARequest_HoldsTheValue()
    {
        byte[] share = await this.ReadAsync("share-organization-a", "member@share.vn", Guid.NewGuid()).ConfigureAwait(true);

        Assert.NotEmpty(_log.Lines);
        string all = string.Join('\n', _log.Lines);
        foreach (string form in new[]
        {
            Convert.ToHexString(share),
            Convert.ToBase64String(share),
            BitConverter.ToString(share),
            string.Join(", ", share),
            string.Join(",", share),
            string.Join(" ", share),
        })
        {
            Assert.DoesNotContain(form, all, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task TheHandler_ZeroesTheValueItSent()
    {
        byte[] held = [.. Enumerable.Repeat((byte)0xA7, 32)];
        await this.RestartAsync(new FixedShare(held)).ConfigureAwait(true);

        byte[] received = await this.ReadAsync("share-organization-a", "member@share.vn", Guid.NewGuid()).ConfigureAwait(true);

        Assert.Equal(Enumerable.Repeat((byte)0xA7, 32), received);
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(30));
        while (held.Any(static b => b != 0))
        {
            await Task.Delay(10, limit.Token).ConfigureAwait(true);
        }
    }

    private async Task RestartAsync(ILocalDataKeyShareService fake)
    {
        await this.DisposeAsync().ConfigureAwait(false);
        _fake = fake;
        _store = new InMemoryIdentityStore();
        await this.InitializeAsync().ConfigureAwait(false);
    }

    private AuditLogEntry Audit(OrganizationId organization, MemberId member, AuditAction action)
        => AuditLogEntry.Create(organization, member, action, _time.GetUtcNow(), targetMemberId: member);

    private async Task<byte[]> ReadAsync(string slug, string email, Guid device)
    {
        SocketSession session = await this.SignInAsync(slug, email, device: device).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            LocalDataKeyShareOutcome outcome = await session.DeviceSessions.GetLocalDataKeyShareAsync().ConfigureAwait(false);
            Assert.Equal(LocalDataKeyShareResult.Received, outcome.Result);
            return outcome.KeyShare;
        }
    }

    private async Task<SocketSession> SignInAsync(string slug, string email, bool expectMustChangePassword = false, Guid? device = null)
    {
        SocketSession session = this.CreateClient();
        Assert.True((await session.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
        Nx.Socket.Identity.Sessions.SignInWithPasswordOutcome outcome = await session
            .DeviceSessions.SignInWithPasswordAsync(slug, email, Password, device ?? Guid.NewGuid(), "Desktop")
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

    private sealed class FixedShare(byte[] share) : ILocalDataKeyShareService
    {
        public Task<(OpStatus Status, byte[] KeyShare)> GetOrCreateAsync(RequestContext context, CancellationToken ct = default)
            => Task.FromResult((OpStatus.Ok, share));
    }

    private sealed class EveryLevelLogger : ILogger
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => this.Lines.Enqueue(formatter(state, exception) + " " + state + " " + exception);
    }
}
