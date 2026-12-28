// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Chat;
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

/// <summary>Pins that the shared room-access guard resolves room and membership in one store lookup with unchanged statuses.</summary>
public sealed class RoomAccessLookupCountTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryChatStore _chat;
    private readonly CountingRoomStore _rooms;
    private readonly RoomSyncService _sync;
    private readonly RoomPresenceService _presence;
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private bool _organizationSeeded;

    public RoomAccessLookupCountTests()
    {
        _chat = new InMemoryChatStore(_time, _identity);
        _rooms = new CountingRoomStore(_chat);
        _sync = new RoomSyncService(_rooms, _chat, _identity, new NullRealtime(), _time, _rooms);
        _presence = new RoomPresenceService(_rooms, _rooms, new NullNotifier());
    }

    [Fact]
    public async Task RequireRoomMember_Member_UsesOneRoomWithMembershipLookup()
    {
        (RoomId room, MemberId caller) = this.SeedRoom(RoomKind.PublicChannel);

        Assert.Equal(OpStatus.Ok, await _presence.SetTypingAsync(this.Context(caller), room, true, null).ConfigureAwait(true));
        this.AssertCounts(1, 0, 0);

        _rooms.Reset();
        SyncRoomResult sync = await _sync.SyncRoomAsync(this.Context(caller), room, 0, 10).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, sync.Status);
        this.AssertCounts(1, 0, 0);
    }

    [Fact]
    public async Task SetTyping_Member_DoesNotReadSeparateRoomOrMembership()
    {
        (RoomId room, MemberId caller) = this.SeedRoom(RoomKind.PublicChannel);

        OpStatus status = await _presence.SetTypingAsync(this.Context(caller), room, true, null).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        this.AssertCounts(1, 0, 0);
    }

    [Fact]
    public async Task RequireRoomMember_UnknownRoom_ReturnsNotFoundWithOneLookup()
    {
        (RoomId _, MemberId caller) = this.SeedRoom(RoomKind.PublicChannel);

        OpStatus status = await _presence.SetTypingAsync(this.Context(caller), RoomId.NewVersion7(), true, null).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, status);
        this.AssertCounts(1, 0, 0);
    }

    [Fact]
    public async Task RequireRoomMember_NonMemberPrivateRoom_ReturnsNotFound_PublicRoom_ReturnsForbidden()
    {
        (RoomId privateRoom, MemberId _) = this.SeedRoom(RoomKind.PrivateChannel);
        (RoomId publicRoom, MemberId _) = this.SeedRoom(RoomKind.PublicChannel);
        MemberId outsider = this.SeedMember("Outsider");

        OpStatus privateStatus = await _presence.SetTypingAsync(this.Context(outsider), privateRoom, true, null).ConfigureAwait(true);
        OpStatus publicStatus = await _presence.SetTypingAsync(this.Context(outsider), publicRoom, true, null).ConfigureAwait(true);

        Assert.Equal(ChatDomainPolicy.ResolveNonMemberStatus(RoomKind.PrivateChannel), privateStatus);
        Assert.Equal(OpStatus.NotFound, privateStatus);
        Assert.Equal(ChatDomainPolicy.ResolveNonMemberStatus(RoomKind.PublicChannel), publicStatus);
        Assert.Equal(OpStatus.Forbidden, publicStatus);
        this.AssertCounts(2, 0, 0);
    }

    [Fact]
    public async Task RequireRoomMember_CrossOrganizationRoom_ReturnsNotFound()
    {
        (RoomId room, MemberId _) = this.SeedRoom(RoomKind.PublicChannel);
        OrganizationId other = OrganizationId.NewVersion7();
        MemberId foreign = this.SeedMember("Foreign", organization: other);

        OpStatus status = await _presence.SetTypingAsync(this.Context(other, foreign), room, true, null).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, status);
        Assert.Equal([other], _rooms.OrganizationsQueried);
        this.AssertCounts(1, 0, 0);
    }

    [Fact]
    public async Task RequireRoomMember_InactiveCaller_ReturnsForbiddenWithOneLookup()
    {
        (RoomId room, MemberId _) = this.SeedRoom(RoomKind.PublicChannel);
        MemberId inactive = this.SeedMember("Inactive", MemberStatus.Disabled);

        OpStatus status = await _presence.SetTypingAsync(this.Context(inactive), room, true, null).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
        this.AssertCounts(1, 0, 0);
    }

    private void AssertCounts(int withMembership, int room, int member)
    {
        Assert.Equal(withMembership, _rooms.GetRoomActorCalls);
        Assert.Equal(room, _rooms.GetRoomCalls);
        Assert.Equal(member, _rooms.GetRoomMemberCalls);
    }

    private (RoomId Room, MemberId Caller) SeedRoom(RoomKind kind)
    {
        DateTimeOffset now = _time.GetUtcNow();
        RoomId room = RoomId.NewVersion7();
        MemberId owner = this.SeedMember("Owner");
        MemberId peer = this.SeedMember("Peer");
        _chat.SeedRoom(
            new RoomRecord
            {
                OrganizationId = _organization,
                Id = room,
                Kind = kind,
                Name = "room",
                CreatedBy = owner,
                CreatedAt = now,
                MemberCount = 2,
            },
            [
                new RoomMemberRecord { OrganizationId = _organization, RoomId = room, MemberId = owner, Role = RoomMemberRole.Owner, JoinedAt = now },
                new RoomMemberRecord { OrganizationId = _organization, RoomId = room, MemberId = peer, Role = RoomMemberRole.Member, JoinedAt = now },
            ]);
        return (room, owner);
    }

    private MemberId SeedMember(string displayName, MemberStatus status = MemberStatus.Active, OrganizationId? organization = null)
    {
        OrganizationId tenant = organization ?? _organization;
        MemberId memberId = MemberId.NewVersion7();
        DateTimeOffset now = _time.GetUtcNow();
        bool seeded = tenant == _organization && _organizationSeeded;
        if (!seeded)
        {
            _identity.UpsertOrganizationAsync(new OrganizationRecord
            {
                Id = tenant,
                Slug = $"slug-{tenant.Value:N}",
                Name = "Test Organization",
                Status = OrganizationStatus.Active,
                CreatedAt = now,
                ChatReceiptsEnabled = true,
            }).GetAwaiter().GetResult();
            _identity.EnsureSystemRolesSeededAsync(tenant, SystemRoleCatalog.CreateSystemRoles(tenant, now)).GetAwaiter().GetResult();
            if (tenant == _organization)
            {
                _organizationSeeded = true;
            }
        }

        IReadOnlyList<OrganizationRoleDefinition> roles = _identity.ListOrganizationRolesAsync(tenant).GetAwaiter().GetResult();
        RoleId roleId = roles.First(r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal)).Id;
        _identity.CreateProvisionedMemberAsync(
            tenant,
            new MemberRecord
            {
                OrganizationId = tenant,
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
                OrganizationId = tenant,
                Id = Guid.CreateVersion7(),
                ActorMemberId = memberId,
                TargetMemberId = memberId,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = now,
            }).GetAwaiter().GetResult();
        return memberId;
    }

    private RequestContext Context(MemberId memberId, OrganizationId? organization = null)
        => this.Context(organization ?? _organization, memberId);

    private RequestContext Context(OrganizationId organization, MemberId memberId)
    {
        IReadOnlyList<OrganizationRoleDefinition> systemRoles = SystemRoleCatalog.CreateSystemRoles(organization, _time.GetUtcNow());
        OrganizationRoleDefinition[] assigned = [.. systemRoles.Where(r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal))];
        return new RequestContext(
            organization,
            memberId,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Member,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions(assigned),
            1,
            1UL,
            CancellationToken.None);
    }

    private sealed class CountingRoomStore : IRoomStore, IRoomAccessStore
    {
        private readonly InMemoryChatStore _inner;

        public CountingRoomStore(InMemoryChatStore inner) => _inner = inner;

        public int GetRoomCalls { get; private set; }

        public int GetRoomMemberCalls { get; private set; }

        public int GetRoomActorCalls { get; private set; }

        public List<OrganizationId> OrganizationsQueried { get; } = [];

        public void Reset()
        {
            this.GetRoomCalls = 0;
            this.GetRoomMemberCalls = 0;
            this.GetRoomActorCalls = 0;
            this.OrganizationsQueried.Clear();
        }

        public Task<RoomRecord?> GetRoomAsync(OrganizationId organizationId, RoomId roomId, CancellationToken ct = default)
        {
            this.GetRoomCalls++;
            return _inner.GetRoomAsync(organizationId, roomId, ct);
        }

        public Task<RoomMemberRecord?> GetRoomMemberAsync(OrganizationId organizationId, RoomId roomId, MemberId memberId, CancellationToken ct = default)
        {
            this.GetRoomMemberCalls++;
            return _inner.GetRoomMemberAsync(organizationId, roomId, memberId, ct);
        }

        public Task<RoomWithMembership?> GetRoomWithMembershipAsync(OrganizationId organizationId, RoomId roomId, MemberId memberId, CancellationToken ct = default)
            => _inner.GetRoomWithMembershipAsync(organizationId, roomId, memberId, ct);

        public Task<bool> IsFileClearedForMemberAsync(OrganizationId organizationId, RoomId roomId, MemberId memberId, StorageObjectId objectId, CancellationToken ct = default)
            => _inner.IsFileClearedForMemberAsync(organizationId, roomId, memberId, objectId, ct);

        public Task<RoomActorRead> GetRoomActorAsync(OrganizationId organizationId, RoomId roomId, MemberId memberId, CancellationToken ct = default)
        {
            this.GetRoomActorCalls++;
            this.OrganizationsQueried.Add(organizationId);
            return _inner.GetRoomActorAsync(organizationId, roomId, memberId, ct);
        }

        public Task<RoomMemberRecord?> GetLiveRoomMemberAsync(OrganizationId organizationId, RoomId roomId, MemberId memberId, CancellationToken ct = default)
            => _inner.GetLiveRoomMemberAsync(organizationId, roomId, memberId, ct);

        public Task<(RoomMemberRecord? Member, bool FileCleared)> GetLiveRoomMemberForFileAsync(OrganizationId organizationId, RoomId roomId, MemberId memberId, StorageObjectId objectId, CancellationToken ct = default)
            => _inner.GetLiveRoomMemberForFileAsync(organizationId, roomId, memberId, objectId, ct);

        public Task<IReadOnlyList<RoomMemberRecord>> ListRoomMembersAsync(OrganizationId organizationId, RoomId roomId, CancellationToken ct = default)
            => _inner.ListRoomMembersAsync(organizationId, roomId, ct);

        public Task<IReadOnlyList<RoomReadCursor>> ListRoomReadCursorsAsync(OrganizationId organizationId, RoomId roomId, CancellationToken ct = default)
            => _inner.ListRoomReadCursorsAsync(organizationId, roomId, ct);

        public Task<IReadOnlyList<RoomId>> ListActiveMemberRoomIdsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
            => _inner.ListActiveMemberRoomIdsAsync(organizationId, memberId, ct);

        public Task<(RoomRecord Room, bool Created)> OpenOrCreateDirectRoomAsync(OrganizationId organizationId, RoomId candidateRoomId, MemberId callerId, MemberId directLow, MemberId directHigh, DateTimeOffset nowUtc, CancellationToken ct = default)
            => _inner.OpenOrCreateDirectRoomAsync(organizationId, candidateRoomId, callerId, directLow, directHigh, nowUtc, ct);

        public Task<RoomRecord> CreateChannelAsync(OrganizationId organizationId, RoomRecord room, IReadOnlyList<RoomMemberRecord> initialMembers, CancellationToken ct = default)
            => _inner.CreateChannelAsync(organizationId, room, initialMembers, ct);

        public Task<IReadOnlyList<PublicChannelRecord>> ListPublicChannelsAsync(OrganizationId organizationId, MemberId callerId, string nameQuery, RoomId afterRoomId, int limit, CancellationToken ct = default)
            => _inner.ListPublicChannelsAsync(organizationId, callerId, nameQuery, afterRoomId, limit, ct);

        public Task<(bool Joined, int MetadataVersion, RoomInvitationId SettledInvitationId)> JoinPublicChannelAsync(OrganizationId organizationId, RoomId roomId, MemberId memberId, DateTimeOffset nowUtc, CancellationToken ct = default)
            => _inner.JoinPublicChannelAsync(organizationId, roomId, memberId, nowUtc, ct);

        public Task<(IReadOnlyList<MemberId> Added, IReadOnlyList<ClosedRoomInvitation> Settled)> AddRoomMembersAsync(OrganizationId organizationId, RoomId roomId, IReadOnlyList<MemberId> memberIds, DateTimeOffset nowUtc, CancellationToken ct = default)
            => _inner.AddRoomMembersAsync(organizationId, roomId, memberIds, nowUtc, ct);

        public Task<(bool Removed, RoomInvitationId CancelledInvitationId)> LeaveRoomAsync(OrganizationId organizationId, RoomId roomId, MemberId memberId, CancellationToken ct = default)
            => _inner.LeaveRoomAsync(organizationId, roomId, memberId, ct);
    }

    private sealed class NullNotifier : IRoomPresenceNotifier
    {
        public Task PublishTypingAsync(OrganizationId organizationId, RoomId roomId, MemberId memberId, bool isTyping, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishReadReceiptAsync(OrganizationId organizationId, RoomId roomId, MemberId memberId, long lastReadSeq, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class NullRealtime : IRealtimePublisher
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
