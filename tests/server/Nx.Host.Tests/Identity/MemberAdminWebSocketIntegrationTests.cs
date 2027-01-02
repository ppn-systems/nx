// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Codec.Pooling;
using Nx.Abstractions.Identity.Organizations;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.Organizations;
using Nx.Application.Identity.Roles;
using Nx.Application.Identity.Sessions;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Members.C2S;
using Nx.Contracts.Identity.Members.S2C;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Identity.Sessions.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Host.Tests.Fixtures;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Nx.Socket.Connection;
using Nx.Socket.Identity.Members;
using Xunit;

namespace Nx.Host.Tests.Identity;

[Collection("NxHostWebSocket")]
public sealed class MemberAdminWebSocketIntegrationTests : IAsyncLifetime
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 15, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _store = new();
    private string _tempDir = string.Empty;
    private HostRuntime? _runtime;
    private Uri _wsUri = new("ws://127.0.0.1:57360/ws/");
    private string _serverPublicKeyHex = string.Empty;

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nx-host-memberadmin-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);


        TestPbkdf2Config.EnsureFastIterations();
        _ = await new ServerBootstrapService(_store, _store, _store, _store, _time).BootstrapAsync(new BootstrapOrganizationCommand
        {
            OrganizationSlug = "admin-organization",
            OrganizationName = "Admin Organization",
            OwnerEmail = "owner@admin.vn",
            OwnerDisplayName = "Admin Owner",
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
                    MemberAdmin = new MemberAdminService(
                        _store,
                        _store,
                        _store,
                        new MemberPermissionResolver(_store, _store, _store, realtime.Publisher, _time),
                        realtime.Publisher,
                        _time,
                        new InMemoryPushDeviceRegistry(),
                        new InMemoryDataSubjectStore(), _store),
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
    public async Task SetMemberDisabled_DisconnectsTargetAndBlocksSignIn()
    {
        SocketSession owner = this.CreateClient();
        SocketSession alice = this.CreateClient();
        SocketSession retry = this.CreateClient();
        try
        {
            await SignInOwnerAsync(owner).ConfigureAwait(true);
            (OpStatus provStatus, Guid aliceId, _) = await owner
                .Members.ProvisionMemberAsync("alice@admin.vn", "Alice", "Temp-Password-123!", mustChangePassword: false, roleGrants: [RoleGrantWire.Permanent(SystemRoleCatalog.MemberSlug)])
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, provStatus);

            Assert.True((await alice.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            Nx.Socket.Identity.Sessions.SignInWithPasswordOutcome aliceSignIn = await alice
                .DeviceSessions.SignInWithPasswordAsync("admin-organization", "alice@admin.vn", "Temp-Password-123!", Guid.NewGuid(), "Phone")
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, aliceSignIn.Status);

            TaskCompletionSource<(Guid SessionId, SessionRevokeReason Reason)> revokedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable sub = alice.Subscribe<SessionRevokedEvent>(pkt => _ = revokedTcs.TrySetResult((pkt.DeviceSessionId, pkt.Reason)));

            using PacketScope<SetMemberDisabled> request = PacketFactory<SetMemberDisabled>.Acquire();
            request.Value.TargetMemberId = aliceId;
            request.Value.Disabled = true;
            using MutationResult result = await owner.RequestAsync<MutationResult>(request.Value).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, result.Status);

            (Guid pushedSession, SessionRevokeReason pushedReason) = await revokedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            Assert.Equal(aliceSignIn.DeviceSessionId, pushedSession);
            Assert.Equal(SessionRevokeReason.AccountDisabled, pushedReason);

            Assert.True((await retry.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            Nx.Socket.Identity.Sessions.SignInWithPasswordOutcome blocked = await retry
                .DeviceSessions.SignInWithPasswordAsync("admin-organization", "alice@admin.vn", "Temp-Password-123!", Guid.NewGuid(), "Phone")
                .ConfigureAwait(true);
            Assert.Equal(IdentityAuthFailure.AccountDisabled, blocked.Failure);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
            await alice.DisposeAsync().ConfigureAwait(true);
            await retry.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData(-1L)]
    [InlineData(long.MaxValue)]
    public async Task ProvisionMember_WithInvalidRoleExpiry_ReturnsInvalid_AndCreatesNoMember(long expiry)
    {
        SocketSession owner = this.CreateClient();
        try
        {
            await SignInOwnerAsync(owner).ConfigureAwait(true);

            (OpStatus status, Guid memberId, _) = await owner
                .Members.ProvisionMemberAsync("expiry@admin.vn", "Expiry", "Temp-Password-123!", mustChangePassword: false, roleGrants: [new RoleGrantWire { Slug = SystemRoleCatalog.MemberSlug, ExpiresAtUnixMs = expiry }])
                .ConfigureAwait(true);
            (OpStatus listStatus, IReadOnlyList<AdminMemberSnapshot> members) = await owner.Members.ListMembersForAdminAsync().ConfigureAwait(true);

            Assert.Equal(OpStatus.Invalid, status);
            Assert.Equal(Guid.Empty, memberId);
            Assert.Equal(OpStatus.Ok, listStatus);
            Assert.DoesNotContain(members, static m => string.Equals(m.Email, "expiry@admin.vn", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task WritesBasedOnAnOlderState_AreAnsweredStale_AndChangeNothing()
    {
        SocketSession owner = this.CreateClient();
        try
        {
            await SignInOwnerAsync(owner).ConfigureAwait(true);
            (OpStatus provStatus, Guid memberId, _) = await owner
                .Members.ProvisionMemberAsync("stale@admin.vn", "Stale", "Temp-Password-123!", mustChangePassword: false, roleGrants: [RoleGrantWire.Permanent(SystemRoleCatalog.MemberSlug)])
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, provStatus);
            (OpStatus created, Guid _) = await owner.Roles.UpsertOrganizationRoleAsync("support", "Support", 50, [Permissions.ChatMessagePost]).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, created);
            long older = await RevisionAsync(owner, "support").ConfigureAwait(true);
            (OpStatus edited, Guid _) = await owner.Roles.UpsertOrganizationRoleAsync("support", "Support 2", 50, [Permissions.ChatMessagePost], baseRevision: older).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, edited);
            long stored = await RevisionAsync(owner, "support").ConfigureAwait(true);

            (OpStatus lateEdit, Guid _) = await owner.Roles.UpsertOrganizationRoleAsync("support", "Late", 50, [Permissions.ChatMessagePost], baseRevision: older).ConfigureAwait(true);
            (OpStatus lateCreate, Guid _) = await owner.Roles.UpsertOrganizationRoleAsync("support", "Late", 50, [Permissions.ChatMessagePost]).ConfigureAwait(true);
            OpStatus lateDelete = await owner.Roles.DeleteOrganizationRoleAsync("support", older).ConfigureAwait(true);
            OpStatus lateRoles = await owner.Roles.SetMemberRolesAsync(
                memberId,
                [RoleGrantWire.Permanent(SystemRoleCatalog.AuditorSlug)],
                [RoleGrantWire.Permanent(SystemRoleCatalog.SupervisorSlug)]).ConfigureAwait(true);

            Assert.Equal([OpStatus.Stale, OpStatus.Stale, OpStatus.Stale, OpStatus.Stale], [lateEdit, lateCreate, lateDelete, lateRoles]);
            Assert.Equal(stored, await RevisionAsync(owner, "support").ConfigureAwait(true));
            (OpStatus listStatus, IReadOnlyList<AdminMemberSnapshot> members) = await owner.Members.ListMembersForAdminAsync().ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, listStatus);
            Assert.Equal([SystemRoleCatalog.MemberSlug], members.Single(m => m.MemberId == memberId).RoleSlugs);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
        }
    }

    private static async Task<long> RevisionAsync(SocketSession owner, string slug)
    {
        (OpStatus status, OrganizationRoleDefinitionWire[] roles) = await owner.Roles.ListOrganizationRolesAsync().ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, status);
        return roles.Single(r => r.Slug == slug).Revision;
    }

    [Fact]
    public async Task SetMemberRoles_GrantWithAndWithoutExpiry_RoundTripsThroughServer()
    {
        SocketSession owner = this.CreateClient();
        try
        {
            await SignInOwnerAsync(owner).ConfigureAwait(true);

            (OpStatus provStatus, Guid memberId, _) = await owner
                .Members.ProvisionMemberAsync("grants@admin.vn", "Grants", "Temp-Password-123!", mustChangePassword: false, roleGrants: [RoleGrantWire.Permanent(SystemRoleCatalog.MemberSlug)])
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, provStatus);

            Assert.Equal(OpStatus.Ok, await owner.Roles.SetMemberRolesAsync(memberId, [RoleGrantWire.Permanent(SystemRoleCatalog.AuditorSlug)], [RoleGrantWire.Permanent(SystemRoleCatalog.MemberSlug)]).ConfigureAwait(true));
            (OpStatus listStatus, IReadOnlyList<AdminMemberSnapshot> members) = await owner.Members.ListMembersForAdminAsync().ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, listStatus);
            Assert.Contains(SystemRoleCatalog.AuditorSlug, members.Single(m => m.MemberId == memberId).RoleSlugs);

            long expiry = _time.GetUtcNow().AddMinutes(30).ToUnixTimeMilliseconds();
            Assert.Equal(
                OpStatus.Ok,
                await owner.Roles.SetMemberRolesAsync(memberId, [new RoleGrantWire { Slug = SystemRoleCatalog.AuditorSlug, ExpiresAtUnixMs = expiry }], [RoleGrantWire.Permanent(SystemRoleCatalog.AuditorSlug)]).ConfigureAwait(true));
            (OpStatus listStatus2, IReadOnlyList<AdminMemberSnapshot> members2) = await owner.Members.ListMembersForAdminAsync().ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, listStatus2);
            Assert.Contains(SystemRoleCatalog.AuditorSlug, members2.Single(m => m.MemberId == memberId).RoleSlugs);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ResetMemberPassword_OldPasswordFails_NewPasswordRequiresChange()
    {
        SocketSession owner = this.CreateClient();
        SocketSession oldTry = this.CreateClient();
        SocketSession newTry = this.CreateClient();
        try
        {
            await SignInOwnerAsync(owner).ConfigureAwait(true);
            (OpStatus provStatus, Guid bobId, _) = await owner
                .Members.ProvisionMemberAsync("bob@admin.vn", "Bob", "Old-Password-123!", mustChangePassword: false, roleGrants: [RoleGrantWire.Permanent(SystemRoleCatalog.MemberSlug)])
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, provStatus);

            using PacketScope<ResetMemberPassword> request = PacketFactory<ResetMemberPassword>.Acquire();
            request.Value.TargetMemberId = bobId;
            request.Value.NewPassword = "Reset-Password-456!";
            using ResetMemberPasswordReply result = await owner.RequestAsync<ResetMemberPasswordReply>(request.Value).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, result.Status);

            Assert.True((await oldTry.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            Nx.Socket.Identity.Sessions.SignInWithPasswordOutcome oldOutcome = await oldTry
                .DeviceSessions.SignInWithPasswordAsync("admin-organization", "bob@admin.vn", "Old-Password-123!", Guid.NewGuid(), "Phone")
                .ConfigureAwait(true);
            Assert.NotEqual(OpStatus.Ok, oldOutcome.Status);

            Assert.True((await newTry.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            Nx.Socket.Identity.Sessions.SignInWithPasswordOutcome newOutcome = await newTry
                .DeviceSessions.SignInWithPasswordAsync("admin-organization", "bob@admin.vn", "Reset-Password-456!", Guid.NewGuid(), "Phone")
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, newOutcome.Status);
            Assert.True(newOutcome.MustChangePassword);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
            await oldTry.DisposeAsync().ConfigureAwait(true);
            await newTry.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ListMembersForAdmin_AsPlainMember_ReturnsForbidden()
    {
        SocketSession owner = this.CreateClient();
        SocketSession member = this.CreateClient();
        try
        {
            await SignInOwnerAsync(owner).ConfigureAwait(true);
            (OpStatus provStatus, _, _) = await owner
                .Members.ProvisionMemberAsync("carol@admin.vn", "Carol", "Temp-Password-123!", mustChangePassword: false, roleGrants: [RoleGrantWire.Permanent(SystemRoleCatalog.MemberSlug)])
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, provStatus);

            Assert.True((await member.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            Nx.Socket.Identity.Sessions.SignInWithPasswordOutcome signIn = await member
                .DeviceSessions.SignInWithPasswordAsync("admin-organization", "carol@admin.vn", "Temp-Password-123!", Guid.NewGuid(), "Phone")
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, signIn.Status);

            using PacketScope<ListMembersForAdmin> request = PacketFactory<ListMembersForAdmin>.Acquire();
            using ListMembersForAdminReply denied = await member.RequestAsync<ListMembersForAdminReply>(request.Value).ConfigureAwait(true);
            Assert.Equal(OpStatus.Forbidden, denied.Status);
            Assert.Empty(denied.Members);

            using PacketScope<ListMembersForAdmin> ownerRequest = PacketFactory<ListMembersForAdmin>.Acquire();
            using ListMembersForAdminReply allowed = await owner.RequestAsync<ListMembersForAdminReply>(ownerRequest.Value).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, allowed.Status);
            AdminMemberWire carol = Assert.Single(allowed.Members, m => m.Email == "carol@admin.vn");
            Assert.Equal(MemberStatus.Active, carol.Status);
            Assert.Equal([SystemRoleCatalog.MemberSlug], carol.RoleGrants.Select(static g => g.Slug));
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
            await member.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ListMembersForAdmin_ReplyOverOneMebibyte_ArrivesWhole_AndTheConnectionStaysUsable()
    {
        int provisioned = await this.SeedMembersWithLongNamesAsync().ConfigureAwait(true);
        ByteCountingRelay relay = new(_wsUri.Port);
        SocketSession owner = this.CreateClient(relay.Uri, _serverPublicKeyHex);
        try
        {
            await SignInOwnerAsync(owner).ConfigureAwait(true);

            long before = relay.BytesFromServer;
            (OpStatus status, IReadOnlyList<AdminMemberSnapshot> members) = await owner.Members.ListMembersForAdminAsync().ConfigureAwait(true);
            long onTheWire = relay.BytesFromServer - before;

            Assert.Equal(OpStatus.Ok, status);
            Assert.Equal(provisioned + 1, members.Count);
            Assert.True(onTheWire > 1_048_576 + 65_536, $"Only {onTheWire} bytes crossed the wire.");

            (OpStatus again, IReadOnlyList<AdminMemberSnapshot> membersAgain) = await owner.Members.ListMembersForAdminAsync().ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, again);
            Assert.Equal(members.Count, membersAgain.Count);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
            await relay.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ProbingSession_KeepsTheDefaultInboundLimit_AndRefusesAReplyOverOneMebibyte()
    {
        _ = await this.SeedMembersWithLongNamesAsync().ConfigureAwait(true);
        SocketSession probing = this.CreateClient(_wsUri, serverPublicKeyHex: null);
        try
        {
            // A small reply arrives first, so the failure below is about the size alone.
            await SignInOwnerAsync(probing).ConfigureAwait(true);

            _ = await Assert.ThrowsAnyAsync<Exception>(() => probing.Members.ListMembersForAdminAsync()).ConfigureAwait(true);
            Assert.False(probing.IsNegotiated);
        }
        finally
        {
            await probing.DisposeAsync().ConfigureAwait(true);
        }
    }

    private async Task<int> SeedMembersWithLongNamesAsync()
    {
        const int Count = 2_500;
        OrganizationRecord organization = (await _store.GetOrganizationBySlugAsync("admin-organization").ConfigureAwait(false))!;
        for (int i = 0; i < Count; i++)
        {
            MemberRecord member = new()
            {
                OrganizationId = organization.Id,
                Id = MemberId.NewVersion7(),
                DisplayName = new string('\u1EC7', 80),
                EmailNormalized = $"{new string('a', 230)}{i}@admin.vn",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                CreatedAt = _time.GetUtcNow(),
            };
            AuditLogEntry audit = new()
            {
                Id = Guid.CreateVersion7(),
                OrganizationId = organization.Id,
                ActorMemberId = member.Id,
                Action = AuditAction.MemberProvisioned,
                TargetMemberId = member.Id,
                CreatedAt = _time.GetUtcNow(),
            };
            await _store.CreateProvisionedMemberAsync(organization.Id, member, [], audit).ConfigureAwait(false);
        }

        return Count;
    }

    private static async Task SignInOwnerAsync(SocketSession owner)
    {
        Assert.True((await owner.ConnectAndNegotiateAsync().ConfigureAwait(false)).IsOk);
        Nx.Socket.Identity.Sessions.SignInWithPasswordOutcome signIn = await owner
            .DeviceSessions.SignInWithPasswordAsync("admin-organization", "owner@admin.vn", "Owner-Password-123!", Guid.NewGuid(), "Desktop")
            .ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, signIn.Status);
    }

    private SocketSession CreateClient() => this.CreateClient(_wsUri, _serverPublicKeyHex);

    private SocketSession CreateClient(Uri uri, string? serverPublicKeyHex)
        => new(new SocketSessionOptions
        {
            WebSocketUri = uri,
            ServerPublicKeyHex = serverPublicKeyHex,
            AllowTofuProbe = serverPublicKeyHex is null,
            Platform = ClientPlatform.Windows,
            Build = "test-audit",
        });
}
