// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Codec.Security.Hashing;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Persistence.Chat;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity;
using Nx.Contracts.Chat.Contacts;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

public sealed class SignInHardeningServiceTests
{
    private const string Password = "Test-Password-123!";
    private static readonly DateTimeOffset s_now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task PreAuthFailures_AreIndistinguishable_AcrossUnknownOrganizationUnknownEmailWrongPasswordDisabledAndSuspended()
    {
        Harness h = new();
        _ = await h.SeedOrganizationAsync("active-organization", OrganizationStatus.Active);
        _ = await h.SeedOrganizationAsync("suspended-organization", OrganizationStatus.Suspended);
        _ = await h.SeedMemberAsync("active-organization", "user@a.vn", MemberStatus.Active, Password);
        _ = await h.SeedMemberAsync("active-organization", "off@a.vn", MemberStatus.Disabled, Password);
        _ = await h.SeedMemberAsync("suspended-organization", "user@s.vn", MemberStatus.Active, Password);

        (string Slug, string Email)[] attempts =
        [
            ("missing-organization", "user@a.vn"),
            ("active-organization", "nobody@a.vn"),
            ("active-organization", "user@a.vn"),
            ("active-organization", "off@a.vn"),
            ("suspended-organization", "user@s.vn"),
        ];

        ulong key = 1;
        foreach ((string slug, string email) in attempts)
        {
            SignInWithPasswordOutcome outcome = await h.SignInAsync(key++, slug, email, "Wrong-Password-999!");
            Assert.False(outcome.Succeeded);
            Assert.Equal(IdentityAuthFailure.InvalidCredentials, outcome.Failure);
        }
    }

    [Fact]
    public async Task DisabledAccount_WithCorrectPassword_ReturnsAccountDisabled()
    {
        Harness h = new();
        _ = await h.SeedOrganizationAsync("organization", OrganizationStatus.Active);
        _ = await h.SeedMemberAsync("organization", "off@a.vn", MemberStatus.Disabled, Password);

        SignInWithPasswordOutcome outcome = await h.SignInAsync(1, "organization", "off@a.vn", Password);
        Assert.False(outcome.Succeeded);
        Assert.Equal(IdentityAuthFailure.AccountDisabled, outcome.Failure);
    }

    [Fact]
    public async Task SuspendedOrganization_WithCorrectPassword_ReturnsOrganizationSuspended()
    {
        Harness h = new();
        _ = await h.SeedOrganizationAsync("organization", OrganizationStatus.Suspended);
        _ = await h.SeedMemberAsync("organization", "user@a.vn", MemberStatus.Active, Password);

        SignInWithPasswordOutcome outcome = await h.SignInAsync(1, "organization", "user@a.vn", Password);
        Assert.False(outcome.Succeeded);
        Assert.Equal(IdentityAuthFailure.OrganizationSuspended, outcome.Failure);
    }

    [Fact]
    public async Task MemberWithoutPasswordHash_ReturnsInvalidCredentials()
    {
        Harness h = new();
        _ = await h.SeedOrganizationAsync("organization", OrganizationStatus.Active);
        _ = await h.SeedMemberAsync("organization", "nohash@a.vn", MemberStatus.Active, null);

        SignInWithPasswordOutcome outcome = await h.SignInAsync(1, "organization", "nohash@a.vn", Password);
        Assert.False(outcome.Succeeded);
        Assert.Equal(IdentityAuthFailure.InvalidCredentials, outcome.Failure);
    }

    [Fact]
    public async Task FiveWrongPasswordsForOneAccount_LocksOutAcrossConnections()
    {
        Harness h = new();
        (OrganizationId organization, MemberId member) = await h.SeedOrganizationWithMemberAsync("organization", "user@a.vn");

        for (ulong i = 1; i <= 5; i++)
        {
            SignInWithPasswordOutcome fail = await h.SignInAsync(i, "organization", "user@a.vn", "Wrong-Password-999!");
            Assert.Equal(IdentityAuthFailure.InvalidCredentials, fail.Failure);
        }

        SignInWithPasswordOutcome locked = await h.SignInAsync(6, "organization", "user@a.vn", Password);
        Assert.False(locked.Succeeded);
        Assert.Equal(IdentityAuthFailure.RateLimited, locked.Failure);
        Assert.Empty(await h.Store.ListActiveDeviceSessionsAsync(organization, member, h.Time.GetUtcNow(), 10));

        h.Time.Advance(TimeSpan.FromSeconds(31));
        SignInWithPasswordOutcome ok = await h.SignInAsync(7, "organization", "user@a.vn", Password);
        Assert.True(ok.Succeeded);
    }

    [Fact]
    public async Task Lockout_GrowsWithFurtherFailures_AndIsCappedAtFifteenMinutes()
    {
        Harness h = new();
        _ = await h.SeedOrganizationWithMemberAsync("organization", "user@a.vn");

        for (ulong i = 1; i <= 5; i++)
        {
            _ = await h.SignInAsync(i, "organization", "user@a.vn", "Wrong-Password-999!");
        }

        // First lock is 30 s; just after it, a further failure locks for 60 s.
        h.Time.Advance(TimeSpan.FromSeconds(31));
        _ = await h.SignInAsync(10, "organization", "user@a.vn", "Wrong-Password-999!");
        h.Time.Advance(TimeSpan.FromSeconds(59));
        Assert.Equal(IdentityAuthFailure.RateLimited, (await h.SignInAsync(11, "organization", "user@a.vn", Password)).Failure);
        h.Time.Advance(TimeSpan.FromSeconds(2));
        Assert.True((await h.SignInAsync(12, "organization", "user@a.vn", Password)).Succeeded);

        // Drive failures far past the cap; the lock must never exceed 15 minutes.
        Harness capped = new();
        _ = await capped.SeedOrganizationWithMemberAsync("organization", "user@a.vn");
        for (ulong i = 1; i <= 20; i++)
        {
            _ = await capped.SignInAsync(i, "organization", "user@a.vn", "Wrong-Password-999!");
            capped.Time.Advance(ConnectionAuthThrottle.MaxLockout + TimeSpan.FromSeconds(1) > ConnectionAuthThrottle.AccountFailureWindow
                ? TimeSpan.Zero
                : ConnectionAuthThrottle.MaxLockout);
        }

        capped.Time.Advance(ConnectionAuthThrottle.MaxLockout + TimeSpan.FromSeconds(1));
        Assert.True((await capped.SignInAsync(99, "organization", "user@a.vn", Password)).Succeeded);
    }

    [Fact]
    public async Task Lockout_ForAnUnknownAccount_IsIdenticalToAKnownOne()
    {
        Harness h = new();
        _ = await h.SeedOrganizationAsync("organization", OrganizationStatus.Active);

        foreach ((string slug, string email) in new[] { ("organization", "ghost@a.vn"), ("no-such-organization", "ghost@a.vn") })
        {
            for (ulong i = 1; i <= 5; i++)
            {
                Assert.Equal(IdentityAuthFailure.InvalidCredentials, (await h.SignInAsync(i, slug, email, Password)).Failure);
            }

            Assert.Equal(IdentityAuthFailure.RateLimited, (await h.SignInAsync(6, slug, email, Password)).Failure);
        }
    }

    [Fact]
    public async Task SuccessfulSignIn_ClearsAccountFailures()
    {
        Harness h = new();
        _ = await h.SeedOrganizationWithMemberAsync("organization", "user@a.vn");

        for (ulong i = 1; i <= 4; i++)
        {
            _ = await h.SignInAsync(i, "organization", "user@a.vn", "Wrong-Password-999!");
        }

        Assert.True((await h.SignInAsync(50, "organization", "user@a.vn", Password)).Succeeded);

        for (ulong i = 60; i < 64; i++)
        {
            Assert.Equal(IdentityAuthFailure.InvalidCredentials, (await h.SignInAsync(i, "organization", "user@a.vn", "Wrong-Password-999!")).Failure);
        }

        Assert.True((await h.SignInAsync(70, "organization", "user@a.vn", Password)).Succeeded);
    }

    [Fact]
    public async Task Failures_ForDifferentAccountsOrOrganizations_DoNotShareALockout()
    {
        Harness h = new();
        _ = await h.SeedOrganizationWithMemberAsync("organization-a", "user@a.vn");
        _ = await h.SeedOrganizationWithMemberAsync("organization-b", "user@a.vn");
        _ = await h.SeedMemberAsync("organization-a", "other@a.vn", MemberStatus.Active, Password);

        for (ulong i = 1; i <= 5; i++)
        {
            _ = await h.SignInAsync(i, "organization-a", "user@a.vn", "Wrong-Password-999!");
        }

        Assert.Equal(IdentityAuthFailure.RateLimited, (await h.SignInAsync(10, "organization-a", "user@a.vn", Password)).Failure);
        Assert.True((await h.SignInAsync(11, "organization-b", "user@a.vn", Password)).Succeeded);
        Assert.True((await h.SignInAsync(12, "organization-a", "other@a.vn", Password)).Succeeded);
    }

    [Fact]
    public void Throttle_StaysBounded_AndExpiresEntries()
    {
        ConnectionAuthThrottle throttle = new();
        DateTimeOffset now = s_now;

        string locked = ConnectionAuthThrottle.BuildAccountKey("organization", "locked@a.vn");
        for (int i = 0; i < ConnectionAuthThrottle.MaxFailedAttemptsPerAccount; i++)
        {
            _ = throttle.RecordAccountFailure(locked, now);
        }

        for (int i = 0; i < ConnectionAuthThrottle.MaxTrackedAccounts + 500; i++)
        {
            _ = throttle.RecordAccountFailure(ConnectionAuthThrottle.BuildAccountKey("organization", $"u{i}@a.vn"), now);
            Assert.True(throttle.TrackedAccountCount <= ConnectionAuthThrottle.MaxTrackedAccounts);
        }

        Assert.True(throttle.IsAccountLocked(locked, now));

        now += ConnectionAuthThrottle.AccountFailureWindow + TimeSpan.FromMinutes(1);
        // Once the table fills again, every expired, unlocked entry from the first batch is purged.
        int newKeys = ConnectionAuthThrottle.MaxTrackedAccounts / 2;
        for (int i = 0; i < newKeys; i++)
        {
            _ = throttle.RecordAccountFailure(ConnectionAuthThrottle.BuildAccountKey("organization", $"fresh{i}@a.vn"), now);
        }

        Assert.False(throttle.IsAccountLocked(locked, now));
        Assert.True(throttle.TrackedAccountCount <= newKeys);
    }

    [Fact]
    public async Task SignIn_PasswordLongerThanMaximum_ReturnsInvalidRequest_AndRecordsNoFailure()
    {
        Harness h = new();
        _ = await h.SeedOrganizationWithMemberAsync("organization", "user@a.vn");
        string tooLong = new('x', IdentityValidationPolicy.MaxPasswordLength + 1);

        for (ulong i = 1; i <= 8; i++)
        {
            SignInWithPasswordOutcome outcome = await h.SignInAsync(i, "organization", "user@a.vn", tooLong);
            Assert.Equal(IdentityAuthFailure.InvalidRequest, outcome.Failure);
        }

        Assert.True((await h.SignInAsync(20, "organization", "user@a.vn", Password)).Succeeded);
        Assert.False(IdentityValidationPolicy.IsValidPassword(tooLong));
        Assert.True(IdentityValidationPolicy.IsValidPassword(new string('x', IdentityValidationPolicy.MaxPasswordLength)));
    }

    [Fact]
    public async Task DeviceName_LongerThanMaximum_IsTruncated_NotRejected()
    {
        Harness h = new();
        (OrganizationId organization, MemberId member) = await h.SeedOrganizationWithMemberAsync("organization", "user@a.vn");

        SignInWithPasswordOutcome outcome = await h.Service.SignInWithPasswordAsync(new SignInWithPasswordCommand
        {
            ConnectionKey = 1,
            OrganizationSlug = "organization",
            Email = "user@a.vn",
            Password = Password,
            DeviceId = Guid.NewGuid(),
            DeviceName = new string('d', 200),
        });

        Assert.True(outcome.Succeeded);
        System.Collections.Generic.IReadOnlyList<DeviceSessionRecord> sessions =
            await h.Store.ListActiveDeviceSessionsAsync(organization, member, h.Time.GetUtcNow(), 10);
        Assert.Equal(IdentityValidationPolicy.MaxDeviceNameLength, Assert.Single(sessions).DeviceName.Length);
    }

    private sealed class Harness
    {
        public Harness()
        {
            TestPbkdf2Config.EnsureFastIterations();
            this.Time = new FakeTimeProvider(s_now);
            NoopRealtimePublisher realtime = new();
            MemberPermissionResolver permissionResolver = new(this.Store, this.Store, this.Store, realtime, this.Time);
            this.Service = new IdentitySessionService(
                this.Store,
                this.Store,
                this.Store,
                new ConnectionAuthThrottle(),
                permissionResolver,
                realtime,
                this.Time,
                NullLogger<IdentitySessionService>.Instance, new InMemoryPushDeviceRegistry(), this.Store);
        }

        public FakeTimeProvider Time { get; }

        public InMemoryIdentityStore Store { get; } = new();

        public IdentitySessionService Service { get; }

        public Task<SignInWithPasswordOutcome> SignInAsync(ulong key, string slug, string email, string password)
            => this.Service.SignInWithPasswordAsync(new SignInWithPasswordCommand
            {
                ConnectionKey = key,
                OrganizationSlug = slug,
                Email = email,
                Password = password,
                DeviceId = Guid.NewGuid(),
            });

        public async Task<OrganizationId> SeedOrganizationAsync(string slug, OrganizationStatus status)
        {
            OrganizationId id = OrganizationId.NewVersion7();
            await this.Store.UpsertOrganizationAsync(new OrganizationRecord
            {
                Id = id,
                Slug = slug,
                Name = slug,
                Status = status,
                CreatedAt = s_now,
            }).ConfigureAwait(true);
            await this.Store.EnsureSystemRolesSeededAsync(id, SystemRoleCatalog.CreateSystemRoles(id, s_now)).ConfigureAwait(true);
            return id;
        }

        public async Task<(OrganizationId, MemberId)> SeedOrganizationWithMemberAsync(string slug, string email)
        {
            OrganizationId organization = await this.SeedOrganizationAsync(slug, OrganizationStatus.Active).ConfigureAwait(true);
            MemberId member = await this.SeedMemberAsync(slug, email, MemberStatus.Active, Password).ConfigureAwait(true);
            return (organization, member);
        }

        public async Task<MemberId> SeedMemberAsync(string slug, string email, MemberStatus status, string? password)
        {
            OrganizationRecord organization = (await this.Store.GetOrganizationBySlugAsync(slug).ConfigureAwait(true))!;
            _ = EmailAddressNormalizer.TryNormalize(email, out string normalized);
            MemberId id = MemberId.NewVersion7();
            await this.Store.CreateProvisionedMemberAsync(
                organization.Id,
                new MemberRecord
                {
                    OrganizationId = organization.Id,
                    Id = id,
                    DisplayName = normalized,
                    EmailNormalized = normalized,
                    Role = OrganizationRole.Member,
                    Status = status,
                    PasswordHash = password is null ? string.Empty : Pbkdf2.Encoded.Hash(password),
                    CreatedAt = s_now,
                },
                [],
                new AuditLogEntry
                {
                    OrganizationId = organization.Id,
                    Id = Guid.CreateVersion7(),
                    ActorMemberId = id,
                    TargetMemberId = id,
                    Action = AuditAction.MemberProvisioned,
                    CreatedAt = s_now,
                }).ConfigureAwait(true);
            return id;
        }
    }

    private sealed class NoopRealtimePublisher : IRealtimePublisher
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
            int metadataVersion = 0,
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
            ContactsChangeKind changeKind,
            Guid subjectId,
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
