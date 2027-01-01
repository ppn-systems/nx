// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Codec.Security.Hashing;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Members;
using Nx.Abstractions.Identity.Sessions;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.Roles;
using Nx.Application.Identity.Sessions;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Chat.Board;
using Nx.Domain.Chat.Contacts;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.Sessions;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Chat;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Identity.Sessions;

public sealed class IdentitySessionServiceTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task AuthThrottle_FiveFailedPasswordAttempts_TriggersShouldDisconnect()
    {
        TestHarness harness = new(s_now);
        _ = await harness.SeedProvisionedMemberAsync("school-a", "teacher@school.edu.vn", OrganizationRole.Member);

        for (int i = 0; i < 4; i++)
        {
            SignInWithPasswordOutcome fail = await harness.Service.SignInWithPasswordAsync(new SignInWithPasswordCommand
            {
                ConnectionKey = 202UL,
                OrganizationSlug = "school-a",
                Email = "teacher@school.edu.vn",
                Password = "wrong-password",
                DeviceId = Guid.NewGuid(),
            });
            Assert.False(fail.Succeeded);
            Assert.Equal(IdentityAuthFailure.InvalidCredentials, fail.Failure);
            Assert.False(fail.ShouldDisconnect);
        }

        SignInWithPasswordOutcome fifth = await harness.Service.SignInWithPasswordAsync(new SignInWithPasswordCommand
        {
            ConnectionKey = 202UL,
            OrganizationSlug = "school-a",
            Email = "teacher@school.edu.vn",
            Password = "wrong-password",
            DeviceId = Guid.NewGuid(),
        });
        Assert.False(fifth.Succeeded);
        Assert.True(fifth.ShouldDisconnect);
    }

    [Fact]
    public async Task SignInWithPassword_TokenRotation_OverlapWindow_AndTheftDetection()
    {
        TestHarness harness = new(s_now);
        (OrganizationId organizationId, MemberId memberId) = await harness.SeedProvisionedMemberAsync(
            "school-a",
            "teacher@school.edu.vn",
            OrganizationRole.Member);

        Guid deviceId = Guid.NewGuid();
        SignInWithPasswordOutcome first = await harness.SignInPasswordAsync(10UL, "school-a", "teacher@school.edu.vn", deviceId);

        Assert.True(first.Succeeded);
        Assert.StartsWith(SessionToken.TokenPrefix, first.SessionToken, StringComparison.Ordinal);
        Assert.Equal(organizationId, first.OrganizationId);
        Assert.Equal(memberId, first.MemberId);
        string token1 = first.SessionToken;

        // Rotate token1 -> token2.
        AuthenticateSessionOutcome rot1 = await harness.Service.AuthenticateSessionAsync(token1, deviceId);
        Assert.True(rot1.Succeeded);
        string token2 = rot1.RotatedSessionToken;
        Assert.NotEqual(token1, token2);

        // Within 60s overlap window, presenting token1 succeeds without rotating again.
        harness.Time.Advance(TimeSpan.FromSeconds(30));
        AuthenticateSessionOutcome overlap = await harness.Service.AuthenticateSessionAsync(token1, deviceId);
        Assert.True(overlap.Succeeded);
        Assert.Equal(token2, overlap.RotatedSessionToken);

        // Past 60s overlap window, presenting token1 is treated as token theft and revokes the session!
        harness.Time.Advance(TimeSpan.FromSeconds(45));
        AuthenticateSessionOutcome theft = await harness.Service.AuthenticateSessionAsync(token1, deviceId);
        Assert.False(theft.Succeeded);
        Assert.Equal(IdentityAuthFailure.SessionRevoked, theft.Failure);
        Assert.Contains(harness.Realtime.DisconnectedSessions, d => d.SessionId == rot1.DeviceSessionId && d.Reason == SessionRevokeReason.TokenReuseDetected);

        // Now even token2 is rejected because the session was revoked and its lookup entries were purged.
        AuthenticateSessionOutcome afterRevoke = await harness.Service.AuthenticateSessionAsync(token2, deviceId);
        Assert.False(afterRevoke.Succeeded);
        Assert.Equal(IdentityAuthFailure.SessionExpired, afterRevoke.Failure);
    }

    [Fact]
    public async Task SignInWithPassword_WithoutPreProvisionedMember_FailsWithInvalidCredentials()
    {
        TestHarness harness = new(s_now);
        OrganizationId organizationId = OrganizationId.NewVersion7();
        await harness.Store.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organizationId,
            Slug = "standalone-organization",
            Name = "Standalone Organization",
            Status = OrganizationStatus.Active,
            CreatedAt = s_now,
        }).ConfigureAwait(true);

        SignInWithPasswordOutcome signIn = await harness.Service.SignInWithPasswordAsync(new SignInWithPasswordCommand
        {
            ConnectionKey = 1UL,
            OrganizationSlug = "standalone-organization",
            Email = "stranger@self.vn",
            Password = "Any-Password-123!",
            DeviceId = Guid.NewGuid(),
        }).ConfigureAwait(true);

        Assert.False(signIn.Succeeded);
        Assert.Equal(IdentityAuthFailure.InvalidCredentials, signIn.Failure);
        Assert.Null(await harness.Store.FindMemberByEmailAsync(organizationId, "stranger@self.vn").ConfigureAwait(true));
    }

    [Fact]
    public async Task RevokeDeviceSession_EnforcesRoleAndCrossOrganizationIsolation()
    {
        TestHarness harness = new(s_now);
        (OrganizationId organizationA, MemberId adminA) = await harness.SeedProvisionedMemberAsync(
            "organization-a",
            "admin@a.vn",
            OrganizationRole.Admin);
        MemberId memberA = await harness.SeedAdditionalProvisionedMemberAsync(organizationA, "m@a.vn", OrganizationRole.Member);
        (_, MemberId memberB) = await harness.SeedProvisionedMemberAsync(
            "organization-b",
            "user@b.vn",
            OrganizationRole.Member);

        SignInWithPasswordOutcome memberASignIn = await harness.SignInPasswordAsync(1UL, "organization-a", "m@a.vn", Guid.NewGuid());
        SignInWithPasswordOutcome memberBSignIn = await harness.SignInPasswordAsync(2UL, "organization-b", "user@b.vn", Guid.NewGuid());

        RequestContext memberAContext = new(
            organizationA,
            memberA,
            memberASignIn.DeviceSessionId,
            Guid.NewGuid(),
            OrganizationRole.Member,
            OrganizationCapabilities.None,
            CreateEffectivePermissions(organizationA, SystemRoleCatalog.MemberSlug),
            1,
            1UL,
            CancellationToken.None);
        RequestContext adminAContext = new(
            organizationA,
            adminA,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Admin,
            OrganizationCapabilities.None,
            CreateEffectivePermissions(organizationA, SystemRoleCatalog.AdminSlug),
            1,
            3UL,
            CancellationToken.None);

        // Regular member cannot revoke another member's session.
        OpStatus denied = await harness.Service.RevokeDeviceSessionAsync(memberAContext, adminA, memberASignIn.DeviceSessionId);
        Assert.Equal(OpStatus.Forbidden, denied);

        // Admin in Organization A cannot revoke Organization B's session even with exact MemberId + SessionId.
        OpStatus crossOrganization = await harness.Service.RevokeDeviceSessionAsync(adminAContext, memberB, memberBSignIn.DeviceSessionId);
        Assert.Equal(OpStatus.NotFound, crossOrganization);

        // Admin in Organization A CAN revoke memberA's session in Organization A.
        OpStatus allowed = await harness.Service.RevokeDeviceSessionAsync(adminAContext, memberA, memberASignIn.DeviceSessionId);
        Assert.Equal(OpStatus.Ok, allowed);
    }

    [Fact]
    public async Task ChangeOwnPassword_WithRevokeOtherSessions_RevokesOtherDevicesAndPreservesCurrent()
    {
        TestHarness harness = new(s_now);
        (OrganizationId organizationId, MemberId memberId) = await harness.SeedProvisionedMemberAsync(
            "revoke-others",
            "user@revoke.vn",
            OrganizationRole.Member);

        Guid deviceA = Guid.NewGuid();
        Guid deviceB = Guid.NewGuid();
        SignInWithPasswordOutcome signInA = await harness.Service.SignInWithPasswordAsync(new SignInWithPasswordCommand
        {
            ConnectionKey = 10UL,
            OrganizationSlug = "revoke-others",
            Email = "user@revoke.vn",
            Password = "Test-Password-123!",
            DeviceId = deviceA,
        });
        SignInWithPasswordOutcome signInB = await harness.Service.SignInWithPasswordAsync(new SignInWithPasswordCommand
        {
            ConnectionKey = 11UL,
            OrganizationSlug = "revoke-others",
            Email = "user@revoke.vn",
            Password = "Test-Password-123!",
            DeviceId = deviceB,
        });
        Assert.True(signInA.Succeeded);
        Assert.True(signInB.Succeeded);

        RequestContext currentContext = new(
            organizationId,
            memberId,
            signInA.DeviceSessionId,
            deviceA,
            OrganizationRole.Member,
            OrganizationCapabilities.None,
            CreateEffectivePermissions(organizationId, SystemRoleCatalog.MemberSlug),
            1,
            10UL,
            CancellationToken.None);

        (OpStatus changeStatus, _) = await harness.Accounts.ChangeOwnPasswordAsync(
            currentContext,
            new ChangeOwnPasswordCommand
            {
                CurrentPassword = "Test-Password-123!",
                NewPassword = "New-Strong-Password-456!",
                RevokeOtherSessions = true,
            });
        Assert.Equal(OpStatus.Ok, changeStatus);

        AuthenticateSessionOutcome currentStillValid = await harness.Service.AuthenticateSessionAsync(signInA.SessionToken, deviceA);
        Assert.True(currentStillValid.Succeeded);

        AuthenticateSessionOutcome otherRevoked = await harness.Service.AuthenticateSessionAsync(signInB.SessionToken, deviceB);
        Assert.False(otherRevoked.Succeeded);

        DeviceSessionRecord? revokedSession = await harness.Store.GetDeviceSessionAsync(organizationId, signInB.DeviceSessionId);
        Assert.NotNull(revokedSession);
        Assert.True(revokedSession.RevokedAt.HasValue);
    }

    [Fact]
    public async Task ChangeOwnPassword_DisabledMember_ReturnsNotFoundAndKeepsPassword()
    {
        TestHarness harness = new(s_now);
        RequestContext context = await DisabledMemberContextAsync(harness, "disabled-password");

        (OpStatus status, _) = await harness.Accounts.ChangeOwnPasswordAsync(
            context,
            new ChangeOwnPasswordCommand
            {
                CurrentPassword = "Test-Password-123!",
                NewPassword = "New-Strong-Password-456!",
            });

        Assert.Equal(OpStatus.NotFound, status);
        MemberRecord? member = await harness.Store.GetMemberAsync(context.OrganizationId, context.MemberId);
        Assert.True(Pbkdf2.Encoded.Verify("Test-Password-123!", member!.PasswordHash!));
    }

    [Fact]
    public async Task UpdateOwnProfile_DisabledMember_ReturnsForbiddenAndKeepsProfile()
    {
        TestHarness harness = new(s_now);
        RequestContext context = await DisabledMemberContextAsync(harness, "disabled-profile");

        MemberProfileOutcome outcome = await harness.Accounts.UpdateOwnProfileAsync(
            context,
            new UpdateOwnProfileCommand { DisplayName = "Changed Name" });

        Assert.Equal(OpStatus.Forbidden, outcome.Status);
        MemberRecord? member = await harness.Store.GetMemberAsync(context.OrganizationId, context.MemberId);
        Assert.NotEqual("Changed Name", member!.DisplayName);
    }

    private static async Task<RequestContext> DisabledMemberContextAsync(TestHarness harness, string slug)
    {
        (OrganizationId organizationId, MemberId memberId) = await harness.SeedProvisionedMemberAsync(
            slug,
            "user@disabled.vn",
            OrganizationRole.Member).ConfigureAwait(false);

        _ = await harness.Store.DisableMemberAsync(
            organizationId,
            memberId,
            SessionRevokeReason.AdminRevoked,
            s_now,
            AuditLogEntry.Create(organizationId, memberId, AuditAction.MemberProvisioned, s_now, targetMemberId: memberId)).ConfigureAwait(false);

        return new RequestContext(
            organizationId,
            memberId,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Member,
            OrganizationCapabilities.None,
            CreateEffectivePermissions(organizationId, SystemRoleCatalog.MemberSlug),
            1,
            20UL,
            CancellationToken.None);
    }

    private static EffectivePermissionSet CreateEffectivePermissions(OrganizationId organizationId, string roleSlug)
    {
        IReadOnlyList<OrganizationRoleDefinition> systemRoles = SystemRoleCatalog.CreateSystemRoles(organizationId, s_now);
        List<OrganizationRoleDefinition> matched = [];
        for (int i = 0; i < systemRoles.Count; i++)
        {
            if (string.Equals(systemRoles[i].Slug, roleSlug, StringComparison.Ordinal))
            {
                matched.Add(systemRoles[i]);
            }
        }

        return EffectivePermissionSet.FromDefinitions(matched);
    }

    private sealed class TestHarness
    {
        public FakeTimeProvider Time { get; }

        public InMemoryIdentityStore Store { get; } = new();

        public RecordingRealtimePublisher Realtime { get; } = new();

        public IdentitySessionService Service { get; }

        public MemberAccountService Accounts { get; }

        public TestHarness(DateTimeOffset start)
        {
            TestPbkdf2Config.EnsureFastIterations();
            this.Time = new FakeTimeProvider(start);
            ConnectionAuthThrottle authThrottle = new();
            MemberPermissionResolver permissionResolver = new(this.Store, this.Store, this.Store, this.Realtime, this.Time);
            this.Accounts = new MemberAccountService(this.Store, this.Store, this.Store, this.Store, this.Realtime, this.Time, new InMemoryStorageObjectStore(), new InMemoryPushDeviceRegistry(), this.Store);
            this.Service = new IdentitySessionService(
                this.Store,
                this.Store,
                this.Store,
                authThrottle,
                permissionResolver,
                this.Realtime,
                this.Time,
                NullLogger<IdentitySessionService>.Instance, new InMemoryPushDeviceRegistry(), this.Store);
        }

        public async Task<(OrganizationId OrganizationId, MemberId MemberId)> SeedProvisionedMemberAsync(
            string slug,
            string email,
            OrganizationRole role)
        {
            OrganizationId organizationId = OrganizationId.NewVersion7();
            DateTimeOffset now = this.Time.GetUtcNow();
            await this.Store.UpsertOrganizationAsync(new OrganizationRecord
            {
                Id = organizationId,
                Slug = slug,
                Name = slug,
                Status = OrganizationStatus.Active,
                CreatedAt = now,
            }).ConfigureAwait(true);

            await this.Store.EnsureSystemRolesSeededAsync(
                organizationId,
                SystemRoleCatalog.CreateSystemRoles(organizationId, now)).ConfigureAwait(true);

            MemberId memberId = await this.SeedAdditionalProvisionedMemberAsync(organizationId, email, role).ConfigureAwait(true);
            return (organizationId, memberId);
        }

        public async Task<MemberId> SeedAdditionalProvisionedMemberAsync(
            OrganizationId organizationId,
            string email,
            OrganizationRole role)
        {
            _ = EmailAddressNormalizer.TryNormalize(email, out string normalized);
            MemberId memberId = MemberId.NewVersion7();
            DateTimeOffset now = this.Time.GetUtcNow();
            string roleSlug = role switch
            {
                OrganizationRole.Owner => SystemRoleCatalog.OwnerSlug,
                OrganizationRole.Admin => SystemRoleCatalog.AdminSlug,
                OrganizationRole.Member => SystemRoleCatalog.MemberSlug,
                OrganizationRole.Guest => SystemRoleCatalog.GuestSlug,
                _ => SystemRoleCatalog.GuestSlug,
            };

            IReadOnlyList<OrganizationRoleDefinition> roles = await this.Store.ListOrganizationRolesAsync(organizationId).ConfigureAwait(true);
            RoleId roleId = default;
            for (int i = 0; i < roles.Count; i++)
            {
                if (string.Equals(roles[i].Slug, roleSlug, StringComparison.Ordinal))
                {
                    roleId = roles[i].Id;
                    break;
                }
            }

            await this.Store.CreateProvisionedMemberAsync(
                organizationId,
                new MemberRecord
                {
                    OrganizationId = organizationId,
                    Id = memberId,
                    DisplayName = normalized,
                    EmailNormalized = normalized,
                    Role = role,
                    Status = MemberStatus.Active,
                    PasswordHash = Pbkdf2.Encoded.Hash("Test-Password-123!"),
                    CreatedAt = now,
                },
                [new MemberRoleAssignment(roleId, null)],
                new AuditLogEntry
                {
                    OrganizationId = organizationId,
                    Id = Guid.CreateVersion7(),
                    ActorMemberId = memberId,
                    TargetMemberId = memberId,
                    Action = AuditAction.MemberProvisioned,
                    CreatedAt = now,
                }).ConfigureAwait(true);

            return memberId;
        }

        public Task<SignInWithPasswordOutcome> SignInPasswordAsync(
            ulong connKey,
            string slug,
            string email,
            Guid deviceId)
            => this.Service.SignInWithPasswordAsync(new SignInWithPasswordCommand
            {
                ConnectionKey = connKey,
                OrganizationSlug = slug,
                Email = email,
                Password = "Test-Password-123!",
                DeviceId = deviceId,
                DeviceName = "TestDevice",
            });
    }

    private sealed class RecordingRealtimePublisher : IRealtimePublisher
    {
        public Task PublishRoomMembersChangedAsync(OrganizationId organizationId, RoomId roomId, ulong? excludeConnectionKey = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishPollChangedAsync(OrganizationId organizationId, RoomId roomId, MessageId messageId, PollRecord poll, MessageHiddenMembers hiddenFrom, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishOwnPollVoteAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, MessageId messageId, PollRecord poll, ulong excludeConnectionKey, CancellationToken ct = default)
            => Task.CompletedTask;

        public IRoomGroupWatch WatchMemberRooms(OrganizationId organizationId, MemberId memberId) => NoRoomGroupWatch.Instance;

        public List<(OrganizationId OrganizationId, MemberId MemberId, DeviceSessionId SessionId, SessionRevokeReason Reason)> DisconnectedSessions { get; } = [];

        public List<(OrganizationId OrganizationId, MemberId MemberId, EffectivePermissionSet Permissions, int Epoch)> PermissionUpdates { get; } = [];

        public Task JoinAuthenticatedGroupsAsync(ulong connectionKey, OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task JoinRoomGroupsAsync(ulong connectionKey, OrganizationId organizationId, IReadOnlyList<RoomId> roomIds, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task AddMemberToRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task RemoveMemberFromRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishRoomMessageChangedAsync(OrganizationId organizationId, MessageRecord message, MessageHiddenMembers hiddenFrom, RoomTimelineEventKind kind, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishRoomMessageCreatedAsync(OrganizationId organizationId, MessageRecord message, ulong? excludeConnectionKey = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishRoomListChangedAsync(
            OrganizationId organizationId,
            MemberId memberId,
            RoomId roomId,
            RoomListChangeKind changeKind,
            long lastReadSeq = 0,
            int mentionCount = 0,
            CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishConversationLabelsChangedAsync(
            OrganizationId organizationId,
            MemberId memberId,
            IReadOnlyList<ConversationLabelRecord> labels,
            ulong? excludeConnectionKey = null,
            CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishContactsChangedAsync(
            OrganizationId organizationId,
            MemberId memberId,
            CancellationToken ct = default)
            => Task.CompletedTask;

        public Task DisconnectDeviceSessionAsync(OrganizationId organizationId, MemberId memberId, DeviceSessionId sessionId, SessionRevokeReason reason, CancellationToken ct = default)
        {
            this.DisconnectedSessions.Add((organizationId, memberId, sessionId, reason));
            return Task.CompletedTask;
        }

        public Task DisconnectMemberAsync(OrganizationId organizationId, MemberId memberId, SessionRevokeReason reason, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task NotifyMemberPermissionsChangedAsync(
            OrganizationId organizationId,
            MemberId memberId,
            EffectivePermissionSet permissions,
            int permissionEpoch,
            CancellationToken ct = default)
        {
            this.PermissionUpdates.Add((organizationId, memberId, permissions, permissionEpoch));
            return Task.CompletedTask;
        }
    }
}
