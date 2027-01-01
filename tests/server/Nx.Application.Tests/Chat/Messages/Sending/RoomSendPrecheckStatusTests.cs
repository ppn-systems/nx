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

namespace Nx.Application.Tests.Chat.Messages.Sending;

/// <summary>Pins the <c>SendMessageAsync</c> status precedence after the pre-send reads were batched into one precheck.</summary>
public sealed class RoomSendPrecheckStatusTests
{
    private readonly InMemoryIdentityStore _identityStore = new();
    private readonly InMemoryChatStore _chatStore;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero));
    private readonly ChatTestServices _service;

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly OrganizationId _otherOrganization = OrganizationId.NewVersion7();
    private readonly MemberId _alice = MemberId.NewVersion7();
    private readonly MemberId _bob = MemberId.NewVersion7();
    private readonly MemberId _carol = MemberId.NewVersion7();
    private readonly MemberId _disabled = MemberId.NewVersion7();
    private readonly MemberId _outsider = MemberId.NewVersion7();

    public RoomSendPrecheckStatusTests()
    {
        _chatStore = new InMemoryChatStore(_time, _identityStore);
        _service = ChatRoomServiceComposer.Create(_chatStore, _identityStore, new NullRealtimePublisher(), _time);
        this.Seed(_organization, _alice, OrganizationRole.Member, MemberStatus.Active);
        this.Seed(_organization, _bob, OrganizationRole.Member, MemberStatus.Active);
        this.Seed(_organization, _carol, OrganizationRole.Member, MemberStatus.Active);
        this.Seed(_organization, _disabled, OrganizationRole.Member, MemberStatus.Disabled);
        this.Seed(_otherOrganization, _outsider, OrganizationRole.Member, MemberStatus.Active);
    }

    [Fact]
    public async Task SendMessage_CallerDisabled_ReturnsForbidden()
    {
        RoomId room = await this.CreateChannelAsync(RoomKind.PublicChannel, [_bob]).ConfigureAwait(true);
        SendMessageResult result = await this.SendAsync(_disabled, room).ConfigureAwait(true);
        Assert.Equal(OpStatus.Forbidden, result.Status);
    }

    [Fact]
    public async Task SendMessage_CallerNotInOrganization_ReturnsForbidden()
    {
        RoomId room = await this.CreateChannelAsync(RoomKind.PublicChannel, [_bob]).ConfigureAwait(true);
        SendMessageResult result = await this.SendAsync(MemberId.NewVersion7(), room).ConfigureAwait(true);
        Assert.Equal(OpStatus.Forbidden, result.Status);
    }

    [Fact]
    public async Task SendMessage_RoomMissing_ReturnsNotFound()
    {
        SendMessageResult result = await this.SendAsync(_alice, RoomId.NewVersion7()).ConfigureAwait(true);
        Assert.Equal(OpStatus.NotFound, result.Status);
    }

    [Fact]
    public async Task SendMessage_NonMemberOfChannel_ReturnsResolveNonMemberStatus()
    {
        RoomId room = await this.CreateChannelAsync(RoomKind.PrivateChannel, [_bob]).ConfigureAwait(true);
        SendMessageResult result = await this.SendAsync(_carol, room).ConfigureAwait(true);
        Assert.Equal(ChatDomainPolicy.ResolveNonMemberStatus(RoomKind.PrivateChannel), result.Status);
    }

    [Fact]
    public async Task SendMessage_NonMemberOfDirectRoom_ReturnsResolveNonMemberStatus()
    {
        RoomId room = await this.OpenDirectAsync(_alice, _bob).ConfigureAwait(true);
        SendMessageResult result = await this.SendAsync(_carol, room).ConfigureAwait(true);
        Assert.Equal(ChatDomainPolicy.ResolveNonMemberStatus(RoomKind.Direct), result.Status);
    }

    [Fact]
    public async Task SendMessage_ArchivedRoom_ReturnsNotFound()
    {
        RoomId room = await this.CreateChannelAsync(RoomKind.PublicChannel, [_bob]).ConfigureAwait(true);
        OpStatus deleted = await _service.DeleteRoomAsync(this.Context(_alice), room).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, deleted);
        SendMessageResult result = await this.SendAsync(_bob, room).ConfigureAwait(true);
        Assert.Equal(OpStatus.NotFound, result.Status);
    }

    [Fact]
    public async Task SendMessage_ModeratorsOnlyRoomAsMember_ReturnsForbidden()
    {
        RoomId room = await this.CreateChannelAsync(RoomKind.PublicChannel, [_bob]).ConfigureAwait(true);
        OpStatus update = await _service.UpdateRoomManagementAsync(
            this.Context(_alice), room, RoomMemberPermissions.None, false, true, 0).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, update);
        SendMessageResult result = await this.SendAsync(_bob, room).ConfigureAwait(true);
        Assert.Equal(OpStatus.Forbidden, result.Status);
    }

    [Fact]
    public async Task SendMessage_DirectRoomStrangerNotAllowed_ReturnsForbidden()
    {
        RoomId room = await this.OpenDirectAsync(_alice, _bob).ConfigureAwait(true);
        await _chatStore.SetAllowStrangerMessagesAsync(_organization, _bob, false).ConfigureAwait(true);
        SendMessageResult result = await this.SendAsync(_alice, room).ConfigureAwait(true);
        Assert.Equal(OpStatus.Forbidden, result.Status);
    }

    [Fact]
    public async Task SendMessage_DirectRoomWithFriend_ReturnsOk()
    {
        RoomId room = await this.OpenDirectAsync(_alice, _bob).ConfigureAwait(true);
        await _chatStore.SetAllowStrangerMessagesAsync(_organization, _bob, false).ConfigureAwait(true);
        _ = await _chatStore.CreateOrAutoAcceptFriendRequestAsync(_organization, FriendRequestId.NewVersion7(), _alice, _bob, "hi", "test", _time.GetUtcNow()).ConfigureAwait(true);
        _ = await _chatStore.CreateOrAutoAcceptFriendRequestAsync(_organization, FriendRequestId.NewVersion7(), _bob, _alice, "hi", "test", _time.GetUtcNow()).ConfigureAwait(true);
        SendMessageResult result = await this.SendAsync(_alice, room).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, result.Status);
    }

    [Fact]
    public async Task SendMessage_MentionAllInDirectRoom_ReturnsInvalid()
    {
        RoomId room = await this.OpenDirectAsync(_alice, _bob).ConfigureAwait(true);
        SendMessageResult result = await this.SendAsync(_alice, room, mentionAll: true).ConfigureAwait(true);
        Assert.Equal(OpStatus.Invalid, result.Status);
    }

    [Fact]
    public async Task SendMessage_MentionAllWithoutPermission_ReturnsForbidden()
    {
        RoomId room = await this.CreateChannelAsync(RoomKind.PublicChannel, [_bob]).ConfigureAwait(true);
        SendMessageResult result = await this.SendAsync(_bob, room, mentionAll: true, role: OrganizationRole.Guest).ConfigureAwait(true);
        Assert.Equal(OpStatus.Forbidden, result.Status);
    }

    [Fact]
    public async Task SendMessage_UnknownMention_ReturnsInvalid()
    {
        RoomId room = await this.CreateChannelAsync(RoomKind.PublicChannel, [_bob]).ConfigureAwait(true);
        SendMessageResult result = await this.SendAsync(_alice, room, mentions: [MemberId.NewVersion7()]).ConfigureAwait(true);
        Assert.Equal(OpStatus.Invalid, result.Status);
    }

    [Fact]
    public async Task SendMessage_DisabledMention_IsDroppedAndSendSucceeds()
    {
        RoomId room = await this.CreateChannelAsync(RoomKind.PublicChannel, [_bob]).ConfigureAwait(true);
        SendMessageResult result = await this.SendAsync(_alice, room, mentions: [_disabled, _bob]).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, result.Status);
        Assert.Equal([_bob], await this.PersistedMentionsAsync(room).ConfigureAwait(true));
    }

    [Fact]
    public async Task SendMessage_EmptyMentionIdWithForbiddenRoom_ReturnsForbiddenNotInvalid()
    {
        RoomId room = await this.CreateChannelAsync(RoomKind.PrivateChannel, [_bob]).ConfigureAwait(true);
        SendMessageResult missingRoom = await this.SendAsync(_alice, RoomId.NewVersion7(), mentions: [MemberId.Empty]).ConfigureAwait(true);
        Assert.Equal(OpStatus.NotFound, missingRoom.Status);

        SendMessageResult forbidden = await this.SendAsync(_disabled, room, mentions: [MemberId.Empty]).ConfigureAwait(true);
        Assert.Equal(OpStatus.Forbidden, forbidden.Status);

        SendMessageResult invalid = await this.SendAsync(_alice, room, mentions: [MemberId.Empty]).ConfigureAwait(true);
        Assert.Equal(OpStatus.Invalid, invalid.Status);
    }

    [Fact]
    public async Task SendMessage_DuplicateMentionIds_AppliedOnce()
    {
        RoomId room = await this.CreateChannelAsync(RoomKind.PublicChannel, [_bob, _carol]).ConfigureAwait(true);
        SendMessageResult result = await this.SendAsync(_alice, room, mentions: [_bob, _bob, _carol, _bob]).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, result.Status);
        Assert.Equal([_bob, _carol], await this.PersistedMentionsAsync(room).ConfigureAwait(true));
    }

    private async Task<IReadOnlyList<MemberId>> PersistedMentionsAsync(RoomId room)
    {
        SyncRoomResult sync = await _service.SyncRoomAsync(this.Context(_alice), room, 0, 50).ConfigureAwait(true);
        MessageRecord message = Assert.Single(sync.Messages);
        return message.MentionIds;
    }

    private async Task<RoomId> CreateChannelAsync(RoomKind kind, IReadOnlyList<MemberId> initial)
    {
        OpenRoomResult created = await _service.CreateChannelAsync(
            this.Context(_alice),
            new CreateChannelCommand { Kind = kind, Name = "precheck", InitialMemberIds = [.. initial] }).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, created.Status);
        return created.RoomId;
    }

    private async Task<RoomId> OpenDirectAsync(MemberId from, MemberId to)
    {
        OpenRoomResult opened = await _service.OpenDirectRoomAsync(this.Context(from), to).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, opened.Status);
        return opened.RoomId;
    }

    private Task<SendMessageResult> SendAsync(
        MemberId sender,
        RoomId room,
        bool mentionAll = false,
        IReadOnlyList<MemberId>? mentions = null,
        OrganizationRole role = OrganizationRole.Member)
    {
        return _service.SendMessageAsync(
            this.Context(sender, role),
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
