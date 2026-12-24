// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Chat;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat;
using Nx.Contracts.Chat.Contacts;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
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

/// <summary>Pins <see cref="CallerRoomAccessGuard.RequireRoomActorAsync"/> and the moderation paths built on it.</summary>
public sealed class RoomActorGuardTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryChatStore _chat;
    private readonly NoopRealtime _realtime = new();
    private readonly RoomModerationService _moderation;
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private bool _organizationSeeded;

    public RoomActorGuardTests()
    {
        _chat = new InMemoryChatStore(_time, _identity);
        _moderation = new RoomModerationService(_chat, _chat, _chat, _realtime, _realtime, _time, new InMemoryStorageObjectStore());
    }

    [Fact]
    public async Task RequireRoomActor_EmptyOrganizationOrMember_ReturnsUnauthorized()
    {
        (RoomId room, MemberId owner, _) = this.SeedRoom(RoomKind.PrivateChannel);
        RequestContext empty = this.Context(MemberId.Empty, OrganizationRole.Member);

        RoomAccessCheck noMember = await CallerRoomAccessGuard.RequireRoomActorAsync(_chat, empty, room).ConfigureAwait(true);
        RoomAccessCheck noOrganization = await CallerRoomAccessGuard
            .RequireRoomActorAsync(_chat, this.Context(owner, OrganizationRole.Member, OrganizationId.Empty), room)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Unauthorized, noMember.Status);
        Assert.Equal(OpStatus.Unauthorized, noOrganization.Status);
    }

    [Fact]
    public async Task RequireRoomActor_EmptyRoomId_ReturnsInvalid()
    {
        (_, MemberId owner, _) = this.SeedRoom(RoomKind.PrivateChannel);

        RoomAccessCheck check = await CallerRoomAccessGuard
            .RequireRoomActorAsync(_chat, this.Context(owner, OrganizationRole.Member), RoomId.Empty)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, check.Status);
    }

    [Fact]
    public async Task RequireRoomActor_InactiveCaller_ReturnsForbidden()
    {
        (RoomId room, _, _) = this.SeedRoom(RoomKind.PrivateChannel);
        MemberId disabled = this.SeedMember("Disabled", MemberStatus.Disabled);

        RoomAccessCheck check = await CallerRoomAccessGuard
            .RequireRoomActorAsync(_chat, this.Context(disabled, OrganizationRole.Member), room)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, check.Status);
    }

    [Fact]
    public async Task RequireRoomActor_UnknownRoom_ReturnsNotFoundWithCallerAndNullRoom()
    {
        (_, MemberId owner, _) = this.SeedRoom(RoomKind.PrivateChannel);

        RoomAccessCheck check = await CallerRoomAccessGuard
            .RequireRoomActorAsync(_chat, this.Context(owner, OrganizationRole.Member), RoomId.NewVersion7())
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, check.Status);
        Assert.NotNull(check.Caller);
        Assert.Null(check.Room);
    }

    [Fact]
    public async Task RequireRoomActor_NonMemberOfPrivateChannel_ReturnsOkWithNullMembership()
    {
        (RoomId room, _, MemberId outsider) = this.SeedRoom(RoomKind.PrivateChannel);

        RoomAccessCheck check = await CallerRoomAccessGuard
            .RequireRoomActorAsync(_chat, this.Context(outsider, OrganizationRole.Member), room)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, check.Status);
        Assert.NotNull(check.Room);
        Assert.Null(check.Membership);
    }

    [Fact]
    public async Task RequireRoomActor_Member_ReturnsOkWithCallerRoomAndMembership()
    {
        (RoomId room, MemberId owner, _) = this.SeedRoom(RoomKind.PrivateChannel);

        RoomAccessCheck check = await CallerRoomAccessGuard
            .RequireRoomActorAsync(_chat, this.Context(owner, OrganizationRole.Member), room)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, check.Status);
        Assert.Equal(owner, check.Caller!.Id);
        Assert.Equal(room, check.Room!.Id);
        Assert.Equal(owner, check.Membership!.MemberId);
    }

    [Fact]
    public async Task RequireRoomMember_NonMemberOfPrivateChannel_StillReturnsResolveNonMemberStatus()
    {
        (RoomId room, _, MemberId outsider) = this.SeedRoom(RoomKind.PrivateChannel);

        RoomAccessCheck check = await CallerRoomAccessGuard
            .RequireRoomMemberAsync(_chat, this.Context(outsider, OrganizationRole.Member), room)
            .ConfigureAwait(true);

        Assert.Equal(ChatDomainPolicy.ResolveNonMemberStatus(RoomKind.PrivateChannel), check.Status);
        Assert.Null(check.Membership);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RequireRoomMember_ArchivedRoom_ReturnsNotFoundAndNoRoom(bool asMember)
    {
        (RoomId room, MemberId owner, MemberId outsider) = this.SeedRoom(RoomKind.PublicChannel, archived: true);

        RoomAccessCheck check = await CallerRoomAccessGuard
            .RequireRoomMemberAsync(_chat, this.Context(asMember ? owner : outsider, OrganizationRole.Member), room)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, check.Status);
        Assert.Null(check.Room);
    }

    [Fact]
    public async Task DeleteRoom_NonMemberOrganizationAdmin_Succeeds()
    {
        (RoomId room, _, MemberId admin) = this.SeedRoom(RoomKind.PrivateChannel);

        OpStatus status = await _moderation.DeleteRoomAsync(this.Context(admin, OrganizationRole.Admin), room).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
    }

    [Fact]
    public async Task DeleteRoom_NonMemberRegularMember_ReturnsForbidden()
    {
        (RoomId room, _, MemberId outsider) = this.SeedRoom(RoomKind.PrivateChannel);

        OpStatus status = await _moderation.DeleteRoomAsync(this.Context(outsider, OrganizationRole.Member), room).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
    }

    [Fact]
    public async Task DeleteRoom_UnknownRoom_ReturnsNotFound()
    {
        (_, MemberId owner, _) = this.SeedRoom(RoomKind.PrivateChannel);

        OpStatus status = await _moderation.DeleteRoomAsync(this.Context(owner, OrganizationRole.Member), RoomId.NewVersion7()).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, status);
    }

    [Fact]
    public async Task DeleteRoom_InactiveCaller_ReturnsForbidden()
    {
        (RoomId room, _, _) = this.SeedRoom(RoomKind.PrivateChannel);
        MemberId disabled = this.SeedMember("Disabled", MemberStatus.Disabled);

        OpStatus status = await _moderation.DeleteRoomAsync(this.Context(disabled, OrganizationRole.Admin), room).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
    }

    [Fact]
    public async Task RemoveRoomMember_TargetNotInRoom_ReturnsNotFound()
    {
        (RoomId room, MemberId owner, MemberId outsider) = this.SeedRoom(RoomKind.PrivateChannel);

        OpStatus status = await _moderation.RemoveRoomMemberAsync(this.Context(owner, OrganizationRole.Member), room, outsider).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, status);
    }

    [Fact]
    public async Task SetRoomMemberRole_DirectRoom_ReturnsInvalid()
    {
        (RoomId room, MemberId owner, MemberId other) = this.SeedRoom(RoomKind.Direct);

        OpStatus status = await _moderation.SetRoomMemberRoleAsync(this.Context(owner, OrganizationRole.Member), room, other, RoomMemberRole.Moderator).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, status);
    }

    [Fact]
    public async Task UpdateRoomManagement_NonMemberRegularMember_ReturnsForbidden()
    {
        (RoomId room, _, MemberId outsider) = this.SeedRoom(RoomKind.PrivateChannel);

        OpStatus status = await _moderation
            .UpdateRoomManagementAsync(this.Context(outsider, OrganizationRole.Member), room, RoomMemberPermissions.None, false, false, 0)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
    }

    // Seeds a room with one owner member; returns (room, owner, a second organization member who is NOT in the room).
    // For Direct rooms the second member is added to the room.
    private (RoomId Room, MemberId Owner, MemberId Other) SeedRoom(RoomKind kind, bool archived = false)
    {
        DateTimeOffset now = _time.GetUtcNow();
        MemberId owner = this.SeedMember("Owner", MemberStatus.Active);
        MemberId other = this.SeedMember("Other", MemberStatus.Active);
        RoomId room = RoomId.NewVersion7();
        List<RoomMemberRecord> members =
        [
            new RoomMemberRecord { OrganizationId = _organization, RoomId = room, MemberId = owner, Role = RoomMemberRole.Owner, JoinedAt = now },
        ];
        if (kind == RoomKind.Direct)
        {
            members.Add(new RoomMemberRecord { OrganizationId = _organization, RoomId = room, MemberId = other, Role = RoomMemberRole.Member, JoinedAt = now });
        }

        _chat.SeedRoom(
            new RoomRecord
            {
                OrganizationId = _organization,
                Id = room,
                Kind = kind,
                Name = "room",
                CreatedBy = owner,
                CreatedAt = now,
                ArchivedAt = archived ? now : null,
                MemberCount = members.Count,
            },
            [.. members]);
        return (room, owner, other);
    }

    private MemberId SeedMember(string displayName, MemberStatus status)
    {
        MemberId memberId = MemberId.NewVersion7();
        DateTimeOffset now = _time.GetUtcNow();
        if (!_organizationSeeded)
        {
            _identity.UpsertOrganizationAsync(new OrganizationRecord
            {
                Id = _organization,
                Slug = $"slug-{_organization.Value:N}",
                Name = "Test Organization",
                Status = OrganizationStatus.Active,
                CreatedAt = now,
            }).GetAwaiter().GetResult();
            _identity.EnsureSystemRolesSeededAsync(_organization, SystemRoleCatalog.CreateSystemRoles(_organization, now)).GetAwaiter().GetResult();
            _organizationSeeded = true;
        }

        IReadOnlyList<OrganizationRoleDefinition> roles = _identity.ListOrganizationRolesAsync(_organization).GetAwaiter().GetResult();
        RoleId roleId = roles.First(r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal)).Id;
        _identity.CreateProvisionedMemberAsync(
            _organization,
            new MemberRecord
            {
                OrganizationId = _organization,
                Id = memberId,
                DisplayName = displayName,
                EmailNormalized = $"{memberId.Value:N}@nx.vn",
                Role = OrganizationRole.Member,
                Status = status,
                PasswordHash = "test-hash",
                CreatedAt = now,
            },
            [new MemberRoleAssignment(roleId, null)],
            new AuditLogEntry
            {
                OrganizationId = _organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = memberId,
                TargetMemberId = memberId,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = now,
            }).GetAwaiter().GetResult();
        return memberId;
    }

    private RequestContext Context(MemberId memberId, OrganizationRole role, OrganizationId? organization = null)
    {
        IReadOnlyList<OrganizationRoleDefinition> systemRoles = SystemRoleCatalog.CreateSystemRoles(_organization, _time.GetUtcNow());
        OrganizationRoleDefinition[] assigned = [.. systemRoles.Where(r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal))];
        return new RequestContext(
            organization ?? _organization,
            memberId,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            role,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions(assigned),
            1,
            1UL,
            CancellationToken.None);
    }

    private sealed class NoopRealtime : IRealtimePublisher
    {
        public Task PublishRoomMembersChangedAsync(OrganizationId organizationId, RoomId roomId, ulong? excludeConnectionKey = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishPollChangedAsync(OrganizationId organizationId, RoomId roomId, MessageId messageId, PollRecord poll, MessageHiddenMembers hiddenFrom, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishOwnPollVoteAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, MessageId messageId, PollRecord poll, ulong excludeConnectionKey, CancellationToken ct = default)
            => Task.CompletedTask;

        public IRoomGroupWatch WatchMemberRooms(OrganizationId organizationId, MemberId memberId) => NoRoomGroupWatch.Instance;

        public Task PublishRoomMessageChangedAsync(OrganizationId organizationId, MessageRecord message, MessageHiddenMembers hiddenFrom, RoomTimelineEventKind kind, ulong? excludedConnectionKey, CancellationToken ct = default) => Task.CompletedTask;

        public Task JoinAuthenticatedGroupsAsync(ulong connectionKey, OrganizationId organizationId, MemberId memberId, CancellationToken ct = default) => Task.CompletedTask;

        public Task JoinRoomGroupsAsync(ulong connectionKey, OrganizationId organizationId, IReadOnlyList<RoomId> roomIds, CancellationToken ct = default) => Task.CompletedTask;

        public Task AddMemberToRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, CancellationToken ct = default) => Task.CompletedTask;

        public Task RemoveMemberFromRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishRoomMessageCreatedAsync(OrganizationId organizationId, MessageRecord message, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishRoomListChangedAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, RoomListChangeKind changeKind, long lastReadSeq = 0, int mentionCount = 0, int metadataVersion = 0, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishConversationLabelsChangedAsync(OrganizationId organizationId, MemberId memberId, IReadOnlyList<ConversationLabelRecord> labels, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishContactsChangedAsync(OrganizationId organizationId, MemberId memberId, ContactsChangeKind changeKind, Guid subjectId, CancellationToken ct = default) => Task.CompletedTask;

        public Task DisconnectDeviceSessionAsync(OrganizationId organizationId, MemberId memberId, DeviceSessionId sessionId, SessionRevokeReason reason, CancellationToken ct = default) => Task.CompletedTask;

        public Task DisconnectMemberAsync(OrganizationId organizationId, MemberId memberId, SessionRevokeReason reason, CancellationToken ct = default) => Task.CompletedTask;

        public Task NotifyMemberPermissionsChangedAsync(OrganizationId organizationId, MemberId memberId, EffectivePermissionSet permissions, int permissionEpoch, CancellationToken ct = default) => Task.CompletedTask;
    }
}
