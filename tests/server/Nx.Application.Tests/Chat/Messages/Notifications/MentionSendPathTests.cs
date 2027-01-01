// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Chat.Messages;
using Nx.Abstractions.Chat.Rooms;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Realtime;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Chat;
using Nx.Domain.Chat.Board;
using Nx.Domain.Chat.Contacts;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Server.TestDoubles.Chat;
using Nx.Server.TestDoubles.Identity;
using Xunit;

namespace Nx.Application.Tests.Chat.Messages.Notifications;

/// <summary>Mention behaviour of the send path beyond <c>RoomSendPrecheckStatusTests</c>: room-membership drops, <c>@all</c> rules, outbox and badge effects.</summary>
public sealed class MentionSendPathTests
{
    private readonly InMemoryIdentityStore _identityStore = new();
    private readonly InMemoryChatStore _chatStore;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
    private readonly ChatTestServices _service;

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly MemberId _alice = MemberId.NewVersion7();
    private readonly MemberId _bob = MemberId.NewVersion7();
    private readonly MemberId _carol = MemberId.NewVersion7();
    private readonly MemberId _dave = MemberId.NewVersion7();
    private readonly MemberId _admin = MemberId.NewVersion7();

    public MentionSendPathTests()
    {
        _chatStore = new InMemoryChatStore(_time, _identityStore);
        _service = ChatTestServicesFactory.Create(_chatStore, _identityStore, new NullRealtimePublisher(), _time);
        foreach (MemberId member in new[] { _alice, _bob, _carol, _dave })
        {
            this.Seed(_organization, member, OrganizationRole.Member, MemberStatus.Active);
        }

        this.Seed(_organization, _admin, OrganizationRole.Admin, MemberStatus.Active);
    }

    [Fact]
    public async Task SendMessage_MentionOfOrganizationMemberNotInRoom_IsDroppedFromRowsOutboxAndEchoedMentionIds()
    {
        RoomId room = await this.CreateChannelAsync(RoomKind.PrivateChannel, [_bob]).ConfigureAwait(true);

        SendMessageResult result = await this.SendAsync(_alice, room, mentions: [_dave, _bob]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        Assert.Equal([_bob], await this.PersistedMentionsAsync(room).ConfigureAwait(true));
        IReadOnlyList<NotificationOutboxEntry> outbox = _chatStore.OutboxOf(_organization);
        Assert.DoesNotContain(outbox, e => e.MemberId == _dave);
        Assert.Contains(outbox, e => e.MemberId == _bob && e.Reason == NotificationReason.DirectMention);
    }

    [Fact]
    public async Task SendMessage_MentionAllInLargeChannel_ByPlainMember_ReturnsForbidden()
    {
        RoomId room = await this.CreateLargeChannelAsync().ConfigureAwait(true);
        SendMessageResult result = await this.SendAsync(_bob, room, mentionAll: true).ConfigureAwait(true);
        Assert.Equal(OpStatus.Forbidden, result.Status);
    }

    [Fact]
    public async Task SendMessage_MentionAllInLargeChannel_ByRoomModerator_ReturnsOk()
    {
        RoomId room = await this.CreateLargeChannelAsync().ConfigureAwait(true);
        OpStatus promoted = await _service.SetRoomMemberRoleAsync(this.Context(_alice), room, _bob, RoomMemberRole.Moderator).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, promoted);

        SendMessageResult result = await this.SendAsync(_bob, room, mentionAll: true).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
    }

    [Fact]
    public async Task SendMessage_MentionAllInLargeChannel_ByOrganizationAdminWhoIsRoomMember_ReturnsOk()
    {
        RoomId room = await this.CreateLargeChannelAsync().ConfigureAwait(true);
        OpStatus joined = await _service.JoinPublicChannelAsync(this.Context(_admin, OrganizationRole.Admin), room).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, joined);

        SendMessageResult result = await this.SendAsync(_admin, room, mentionAll: true, callerRole: OrganizationRole.Admin).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
    }

    [Fact]
    public async Task SendMessage_MoreThanFiftyMentions_ReturnsInvalid()
    {
        RoomId room = await this.CreateChannelAsync(RoomKind.PublicChannel, [_bob]).ConfigureAwait(true);
        List<MemberId> many = [.. Enumerable.Range(0, ChatDomainPolicy.MaxMentionsPerMessage + 1).Select(static _ => MemberId.NewVersion7())];

        SendMessageResult result = await this.SendAsync(_alice, room, mentions: many).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
    }

    [Fact]
    public async Task SendMessage_MentionAll_MemberAlsoDirectlyMentioned_GetsSingleDirectMentionOutboxRow()
    {
        RoomId room = await this.CreateChannelAsync(RoomKind.PublicChannel, [_bob, _carol]).ConfigureAwait(true);

        SendMessageResult result = await this.SendAsync(_alice, room, mentionAll: true, mentions: [_bob]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        IReadOnlyList<NotificationOutboxEntry> outbox = _chatStore.OutboxOf(_organization);
        NotificationOutboxEntry bobRow = Assert.Single(outbox, e => e.MemberId == _bob);
        Assert.Equal(NotificationReason.DirectMention, bobRow.Reason);
        NotificationOutboxEntry carolRow = Assert.Single(outbox, e => e.MemberId == _carol);
        Assert.Equal(NotificationReason.MentionAll, carolRow.Reason);
    }

    [Fact]
    public async Task SendMessage_MentionedMemberWithMutedRoom_GetsMentionRowAndBadgeButNoOutboxRow()
    {
        RoomId room = await this.CreateChannelAsync(RoomKind.PublicChannel, [_bob]).ConfigureAwait(true);
        long mutedUntil = _time.GetUtcNow().AddDays(1).ToUnixTimeMilliseconds();
        OpStatus muted = await _service.SetRoomPreferenceAsync(this.Context(_bob), room, false, mutedUntil, false).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, muted);

        SendMessageResult result = await this.SendAsync(_alice, room, mentions: [_bob]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        Assert.Equal([_bob], await this.PersistedMentionsAsync(room).ConfigureAwait(true));
        Assert.Equal(1, await this.MentionCountAsync(_bob, room).ConfigureAwait(true));
        IReadOnlyList<NotificationOutboxEntry> outbox = _chatStore.OutboxOf(_organization);
        Assert.DoesNotContain(outbox, e => e.MemberId == _bob);
    }

    [Fact]
    public async Task SendMessage_MentionAll_DoesNotCreateMessageMentionRowsOrBumpMentionCount()
    {
        RoomId room = await this.CreateChannelAsync(RoomKind.PublicChannel, [_bob, _carol]).ConfigureAwait(true);

        SendMessageResult result = await this.SendAsync(_alice, room, mentionAll: true).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        Assert.Empty(await this.PersistedMentionsAsync(room).ConfigureAwait(true));
        Assert.Equal(0, await this.MentionCountAsync(_bob, room).ConfigureAwait(true));
        Assert.Equal(0, await this.MentionCountAsync(_carol, room).ConfigureAwait(true));
    }

    [Fact]
    public async Task SendMessage_SenderMentionsSelf_SelfIsDroppedAndNotNotified()
    {
        RoomId room = await this.CreateChannelAsync(RoomKind.PublicChannel, [_bob]).ConfigureAwait(true);

        SendMessageResult result = await this.SendAsync(_alice, room, mentions: [_alice, _bob]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        Assert.Equal([_bob], await this.PersistedMentionsAsync(room).ConfigureAwait(true));
        Assert.Equal(0, await this.MentionCountAsync(_alice, room).ConfigureAwait(true));
        IReadOnlyList<NotificationOutboxEntry> outbox = _chatStore.OutboxOf(_organization);
        Assert.DoesNotContain(outbox, e => e.MemberId == _alice);
    }

    private async Task<int> MentionCountAsync(MemberId member, RoomId room)
    {
        SyncRoomsResult rooms = await _service.SyncRoomsAsync(this.Context(member)).ConfigureAwait(true);
        return rooms.Rooms.Single(r => r.RoomId == room).MentionCount;
    }

    private async Task<IReadOnlyList<MemberId>> PersistedMentionsAsync(RoomId room)
    {
        SyncRoomResult sync = await _service.SyncRoomAsync(this.Context(_alice), room, 0, 50).ConfigureAwait(true);
        MessageRecord message = Assert.Single(sync.Messages);
        return message.MentionIds;
    }

    private async Task<RoomId> CreateLargeChannelAsync()
    {
        // alice (creator) + bob + 498 fillers = ChatDomainPolicy.LargeChannelMemberThreshold members.
        RoomId room = await this.CreateChannelAsync(RoomKind.PublicChannel, [_bob]).ConfigureAwait(true);
        List<MemberId> fillers = [];
        for (int i = 0; i < ChatDomainPolicy.LargeChannelMemberThreshold - 2; i++)
        {
            MemberId filler = MemberId.NewVersion7();
            this.Seed(_organization, filler, OrganizationRole.Member, MemberStatus.Active);
            fillers.Add(filler);
        }

        for (int offset = 0; offset < fillers.Count; offset += ChatDomainPolicy.MaxMemberIdsPerRequest)
        {
            OpStatus added = await _service.AddRoomMembersAsync(
                this.Context(_alice), room, [.. fillers.Skip(offset).Take(ChatDomainPolicy.MaxMemberIdsPerRequest)]).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, added);
        }

        return room;
    }

    private async Task<RoomId> CreateChannelAsync(RoomKind kind, IReadOnlyList<MemberId> initial)
    {
        OpenRoomResult created = await _service.CreateChannelAsync(
            this.Context(_alice),
            new CreateChannelCommand { Kind = kind, Name = "mentions", InitialMemberIds = [.. initial] }).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, created.Status);
        return created.RoomId;
    }

    private Task<SendMessageResult> SendAsync(
        MemberId sender,
        RoomId room,
        bool mentionAll = false,
        IReadOnlyList<MemberId>? mentions = null,
        OrganizationRole callerRole = OrganizationRole.Member)
    {
        return _service.SendMessageAsync(
            this.Context(sender, callerRole),
            new SendMessageCommand
            {
                RoomId = room,
                ClientMessageId = Guid.CreateVersion7(),
                Body = "hello",
                MentionAll = mentionAll,
                MentionIds = mentions ?? [],
            });
    }

    private RequestContext Context(MemberId member, OrganizationRole role = OrganizationRole.Member)
    {
        string slug = role == OrganizationRole.Guest ? SystemRoleCatalog.GuestSlug : SystemRoleCatalog.MemberSlug;
        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(_organization, DateTimeOffset.UtcNow);
        EffectivePermissionSet permissions = EffectivePermissionSet.FromDefinitions(
            [.. roles.Where(r => string.Equals(r.Slug, slug, StringComparison.Ordinal))]);
        return new RequestContext(_organization, member, DeviceSessionId.NewVersion7(), Guid.NewGuid(), role, OrganizationCapabilities.None, permissions, 1, 1, default);
    }

    private void Seed(OrganizationId organizationId, MemberId memberId, OrganizationRole role, MemberStatus status)
    {
        DateTimeOffset now = _time.GetUtcNow();
        _identityStore.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organizationId,
            Slug = $"slug-{organizationId.Value:N}",
            Name = "Test Organization",
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).GetAwaiter().GetResult();
        _identityStore.EnsureSystemRolesSeededAsync(organizationId, SystemRoleCatalog.CreateSystemRoles(organizationId, now)).GetAwaiter().GetResult();
        IReadOnlyList<OrganizationRoleDefinition> roles = _identityStore.ListOrganizationRolesAsync(organizationId).GetAwaiter().GetResult();
        RoleId roleId = roles.First(r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal)).Id;
        _identityStore.CreateProvisionedMemberAsync(
            organizationId,
            new MemberRecord
            {
                OrganizationId = organizationId,
                Id = memberId,
                DisplayName = "M",
                EmailNormalized = $"{memberId.Value:N}@nx.vn",
                Role = role,
                Status = status,
                PasswordHash = "test-hash",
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
            }).GetAwaiter().GetResult();
    }

    private sealed class NullRealtimePublisher : IRealtimePublisher
    {
        public Task PublishRoomMembersChangedAsync(OrganizationId organizationId, RoomId roomId, ulong? excludeConnectionKey = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishPollChangedAsync(OrganizationId organizationId, RoomId roomId, MessageId messageId, PollRecord poll, MessageHiddenMembers hiddenFrom, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishOwnPollVoteAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, MessageId messageId, PollRecord poll, ulong excludeConnectionKey, CancellationToken ct = default)
            => Task.CompletedTask;

        public IRoomGroupWatch WatchMemberRooms(OrganizationId organizationId, MemberId memberId) => NoRoomGroupWatch.Instance;

        public List<(OrganizationId OrganizationId, MessageRecord Message, ulong? ExcludeConnectionKey)> PublishedMessages { get; } = [];

        public List<(OrganizationId OrganizationId, MemberId MemberId, RoomId RoomId, RoomListChangeKind Kind, long LastReadSeq, int MentionCount)> ListEvents { get; } = [];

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
        {
            this.PublishedMessages.Add((organizationId, message, excludeConnectionKey));
            return Task.CompletedTask;
        }

        public Task PublishRoomListChangedAsync(
            OrganizationId organizationId,
            MemberId memberId,
            RoomId roomId,
            RoomListChangeKind changeKind,
            long lastReadSeq = 0,
            int mentionCount = 0,
            CancellationToken ct = default)
        {
            this.ListEvents.Add((organizationId, memberId, roomId, changeKind, lastReadSeq, mentionCount));
            return Task.CompletedTask;
        }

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
            => Task.CompletedTask;

        public Task DisconnectMemberAsync(OrganizationId organizationId, MemberId memberId, SessionRevokeReason reason, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task NotifyMemberPermissionsChangedAsync(
            OrganizationId organizationId,
            MemberId memberId,
            EffectivePermissionSet permissions,
            int permissionEpoch,
            CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
