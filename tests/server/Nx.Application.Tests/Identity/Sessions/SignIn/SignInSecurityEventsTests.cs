// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Codec.Security.Hashing;
using Nx.Abstractions.Identity.Sessions;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity.Roles;
using Nx.Application.Identity.Sessions;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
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
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Chat;
using Nx.Server.TestDoubles.Identity;
using Xunit;

namespace Nx.Application.Tests.Identity.Sessions.SignIn;

public sealed class SignInSecurityEventsTests
{
    private const string Password = "Test-Password-123!";
    private const string WrongPassword = "Wrong-Password-999!";
    private static readonly DateTimeOffset s_now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task WrongPassword_KnownMember_AppendsFailedRowWithMemberIdAndNoEmail()
    {
        Harness h = new();
        (OrganizationId organization, MemberId member) = await h.SeedOrganizationWithMemberAsync("organization-a", "user@a.vn");

        SignInWithPasswordOutcome outcome = await h.SignInAsync(1, "organization-a", "user@a.vn", WrongPassword);

        Assert.Equal(IdentityAuthFailure.InvalidCredentials, outcome.Failure);
        AuditLogEntry row = Assert.Single(h.Writer.Entries);
        Assert.Equal(organization, row.OrganizationId);
        Assert.Equal(AuditAction.PasswordSignInFailed, row.Action);
        Assert.Equal(member, row.ActorMemberId);
        Assert.Equal(member, row.TargetMemberId);
        Assert.Equal("{\"failure\":3}", row.DetailJson);
    }

    [Fact]
    public async Task WrongPassword_UnknownEmail_KnownOrganization_AppendsFailedRowWithNullActorAndTarget()
    {
        Harness h = new();
        OrganizationId organization = (await h.SeedOrganizationWithMemberAsync("organization-a", "user@a.vn")).Item1;

        _ = await h.SignInAsync(1, "organization-a", "nobody@a.vn", WrongPassword);

        AuditLogEntry row = Assert.Single(h.Writer.Entries);
        Assert.Equal(organization, row.OrganizationId);
        Assert.Equal(AuditAction.PasswordSignInFailed, row.Action);
        Assert.Null(row.ActorMemberId);
        Assert.Null(row.TargetMemberId);
    }

    [Fact]
    public async Task UnknownOrganizationSlug_AppendsNothing()
    {
        Harness h = new();
        _ = await h.SeedOrganizationWithMemberAsync("organization-a", "user@a.vn");

        SignInWithPasswordOutcome outcome = await h.SignInAsync(1, "missing-organization", "user@a.vn", WrongPassword);

        Assert.Equal(IdentityAuthFailure.InvalidCredentials, outcome.Failure);
        Assert.Empty(h.Writer.Entries);
    }

    [Fact]
    public async Task FifthFailure_AppendsFailedThenLockedOutRow_LockoutSecondsMatchesBaseLockout()
    {
        Harness h = new();
        _ = await h.SeedOrganizationWithMemberAsync("organization-a", "user@a.vn");

        for (ulong i = 1; i <= ConnectionAuthThrottle.MaxFailedAttemptsPerAccount; i++)
        {
            _ = await h.SignInAsync(i, "organization-a", "user@a.vn", WrongPassword);
        }

        Assert.Equal(ConnectionAuthThrottle.MaxFailedAttemptsPerAccount + 1, h.Writer.Entries.Count);
        AuditLogEntry failed = h.Writer.Entries[^2];
        AuditLogEntry locked = h.Writer.Entries[^1];
        Assert.Equal(AuditAction.PasswordSignInFailed, failed.Action);
        Assert.Equal(AuditAction.SignInLockedOut, locked.Action);
        Assert.Equal("{\"lockoutSeconds\":30}", locked.DetailJson);
        Assert.Equal(1, h.Writer.Entries.Count(e => e.Action == AuditAction.SignInLockedOut));
    }

    [Fact]
    public async Task AttemptDuringLockout_ReturnsRateLimited_AppendsNothing()
    {
        Harness h = new();
        _ = await h.SeedOrganizationWithMemberAsync("organization-a", "user@a.vn");
        for (ulong i = 1; i <= ConnectionAuthThrottle.MaxFailedAttemptsPerAccount; i++)
        {
            _ = await h.SignInAsync(i, "organization-a", "user@a.vn", WrongPassword);
        }

        int before = h.Writer.Entries.Count;
        SignInWithPasswordOutcome outcome = await h.SignInAsync(99, "organization-a", "user@a.vn", Password);

        Assert.Equal(IdentityAuthFailure.RateLimited, outcome.Failure);
        Assert.Equal(before, h.Writer.Entries.Count);
    }

    [Fact]
    public async Task AccountDisabled_WithCorrectPassword_AppendsFailedRowWithFailureCode()
    {
        Harness h = new();
        _ = await h.SeedOrganizationAsync("organization-a", OrganizationStatus.Active);
        MemberId member = await h.SeedMemberAsync("organization-a", "off@a.vn", MemberStatus.Disabled, Password);

        SignInWithPasswordOutcome outcome = await h.SignInAsync(1, "organization-a", "off@a.vn", Password);

        Assert.Equal(IdentityAuthFailure.AccountDisabled, outcome.Failure);
        AuditLogEntry row = Assert.Single(h.Writer.Entries);
        Assert.Equal(AuditAction.PasswordSignInFailed, row.Action);
        Assert.Equal(member, row.ActorMemberId);
        Assert.Equal("{\"failure\":4}", row.DetailJson);
    }

    [Fact]
    public async Task OrganizationSuspended_WithCorrectPassword_AppendsFailedRowWithFailureCode()
    {
        Harness h = new();
        _ = await h.SeedOrganizationAsync("organization-s", OrganizationStatus.Suspended);
        MemberId member = await h.SeedMemberAsync("organization-s", "user@s.vn", MemberStatus.Active, Password);

        SignInWithPasswordOutcome outcome = await h.SignInAsync(1, "organization-s", "user@s.vn", Password);

        Assert.Equal(IdentityAuthFailure.OrganizationSuspended, outcome.Failure);
        AuditLogEntry row = Assert.Single(h.Writer.Entries);
        Assert.Equal(member, row.ActorMemberId);
        Assert.Equal("{\"failure\":5}", row.DetailJson);
    }

    [Fact]
    public async Task AuditWriterThrows_SignInStillReturnsInvalidCredentials()
    {
        Harness h = new();
        _ = await h.SeedOrganizationWithMemberAsync("organization-a", "user@a.vn");
        h.Writer.Throw = true;

        SignInWithPasswordOutcome outcome = await h.SignInAsync(1, "organization-a", "user@a.vn", WrongPassword);

        Assert.False(outcome.Succeeded);
        Assert.Equal(IdentityAuthFailure.InvalidCredentials, outcome.Failure);
    }

    [Fact]
    public async Task DetailJson_ContainsOnlyIntegers_NoEmailSlugOrPassword()
    {
        Harness h = new();
        _ = await h.SeedOrganizationWithMemberAsync("organization-secret-slug", "private.person@a.vn");

        for (ulong i = 1; i <= ConnectionAuthThrottle.MaxFailedAttemptsPerAccount; i++)
        {
            _ = await h.SignInAsync(i, "organization-secret-slug", "private.person@a.vn", WrongPassword);
        }

        Assert.Contains(h.Writer.Entries, e => e.DetailJson == "{\"failure\":3}");
        Assert.Contains(h.Writer.Entries, e => e.DetailJson == "{\"lockoutSeconds\":30}");
        foreach (AuditLogEntry entry in h.Writer.Entries)
        {
            string serialized = $"{entry.DetailJson}|{entry.TargetKind}|{entry.TargetId}|{entry.Action}";
            Assert.DoesNotContain("private.person", serialized, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("organization-secret-slug", serialized, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(WrongPassword, serialized, StringComparison.Ordinal);
            Assert.DoesNotContain(Password, serialized, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Success_StillAppendsNoFailureRow()
    {
        Harness h = new();
        _ = await h.SeedOrganizationWithMemberAsync("organization-a", "user@a.vn");

        SignInWithPasswordOutcome outcome = await h.SignInAsync(1, "organization-a", "user@a.vn", Password);

        Assert.True(outcome.Succeeded);
        Assert.Empty(h.Writer.Entries);
    }

    private sealed class RecordingAuditWriter : IIdentityAuditWriter
    {
        public List<AuditLogEntry> Entries { get; } = [];

        public bool Throw { get; set; }

        public Task AppendAsync(OrganizationId organizationId, AuditLogEntry entry, CancellationToken ct = default)
        {
            if (this.Throw)
            {
                throw new InvalidOperationException("audit outage");
            }

            this.Entries.Add(entry);
            return Task.CompletedTask;
        }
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
                NullLogger<IdentitySessionService>.Instance,
                new InMemoryPushDeviceRegistry(), this.Writer);
        }

        public FakeTimeProvider Time { get; }

        public InMemoryIdentityStore Store { get; } = new();

        public RecordingAuditWriter Writer { get; } = new();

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

        public Task PublishRoomMessageCreatedAsync(OrganizationId organizationId, MessageRecord message, ulong? excludeConnectionKey = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishRoomMessageChangedAsync(OrganizationId organizationId, MessageRecord message, MessageHiddenMembers hiddenFrom, RoomTimelineEventKind kind, ulong? excludeConnectionKey = null, CancellationToken ct = default)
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
