// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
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
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Server.TestDoubles.Chat;
using Nx.Server.TestDoubles.Identity;
using Xunit;

namespace Nx.Application.Tests.Chat;

public sealed class ChatRoomServiceTests
{
    private readonly InMemoryIdentityStore _identityStore = new();
    private readonly InMemoryChatStore _chatStore;
    private readonly RecordingRealtimePublisher _realtime = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero));
    private readonly ChatTestServices _service;

    private readonly OrganizationId _organizationA = OrganizationId.NewVersion7();
    private readonly OrganizationId _organizationB = OrganizationId.NewVersion7();
    private readonly MemberId _alice = MemberId.NewVersion7();
    private readonly MemberId _bob = MemberId.NewVersion7();
    private readonly MemberId _guest = MemberId.NewVersion7();
    private readonly MemberId _adminA = MemberId.NewVersion7();
    private readonly MemberId _malloryB = MemberId.NewVersion7();

    public ChatRoomServiceTests()
    {
        _chatStore = new InMemoryChatStore(_time, _identityStore);
        _service = ChatRoomServiceComposer.Create(
            _chatStore,
            _identityStore,
            _realtime,
            _time);

        this.SeedMember(_organizationA, _alice, "Alice", OrganizationRole.Member);
        this.SeedMember(_organizationA, _bob, "Bob", OrganizationRole.Member);
        this.SeedMember(_organizationA, _guest, "Guest", OrganizationRole.Guest);
        this.SeedMember(_organizationA, _adminA, "Admin A", OrganizationRole.Admin);
        this.SeedMember(_organizationB, _malloryB, "Mallory B", OrganizationRole.Owner);
    }

    [Fact]
    public async Task OpenDirectRoom_IsCanonicalAcrossBothDirections_AndRejectsSelfOrCrossOrganization()
    {
        OpenRoomResult aliceToBob = await _service
            .OpenDirectRoomAsync(CreateContext(_organizationA, _alice, OrganizationRole.Member, 101), _bob)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, aliceToBob.Status);
        Assert.True(aliceToBob.Created);

        OpenRoomResult bobToAlice = await _service
            .OpenDirectRoomAsync(CreateContext(_organizationA, _bob, OrganizationRole.Member, 102), _alice)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, bobToAlice.Status);
        Assert.False(bobToAlice.Created);
        Assert.Equal(aliceToBob.RoomId, bobToAlice.RoomId);

        OpenRoomResult selfDm = await _service
            .OpenDirectRoomAsync(CreateContext(_organizationA, _alice, OrganizationRole.Member, 101), _alice)
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Invalid, selfDm.Status);

        OpenRoomResult crossOrganization = await _service
            .OpenDirectRoomAsync(CreateContext(_organizationA, _alice, OrganizationRole.Member, 101), _malloryB)
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.NotFound, crossOrganization.Status);
    }

    [Fact]
    public async Task Channels_EnforceGuestPrivateVisibilityAndManagedLeaveRules()
    {
        OpenRoomResult guestCreate = await _service
            .CreateChannelAsync(
                CreateContext(_organizationA, _guest, OrganizationRole.Guest, 10),
                new CreateChannelCommand { Kind = RoomKind.PublicChannel, Name = "guest-denied" })
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Forbidden, guestCreate.Status);

        OpenRoomResult privRoom = await _service
            .CreateChannelAsync(
                CreateContext(_organizationA, _alice, OrganizationRole.Member, 11),
                new CreateChannelCommand { Kind = RoomKind.PrivateChannel, Name = "secret-team" })
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, privRoom.Status);

        // Private channel is invisible (NotFound) to non-members, including Organization Admins who are not in the room.
        OpStatus adminJoinAttempt = await _service
            .JoinPublicChannelAsync(CreateContext(_organizationA, _adminA, OrganizationRole.Admin, 12), privRoom.RoomId)
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.NotFound, adminJoinAttempt);

        SyncRoomResult nonMemberSync = await _service
            .SyncRoomAsync(CreateContext(_organizationA, _bob, OrganizationRole.Member, 13), privRoom.RoomId, 0, 50)
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.NotFound, nonMemberSync.Status);

        // Owner adds Bob to private channel -> Bob receives Joined event and can sync.
        OpStatus addBob = await _service
            .AddRoomMembersAsync(CreateContext(_organizationA, _alice, OrganizationRole.Member, 11), privRoom.RoomId, [_bob])
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, addBob);
        Assert.Contains(_realtime.ListEvents, e => e.MemberId == _bob && e.RoomId == privRoom.RoomId && e.Kind == RoomListChangeKind.Joined);

        // Managed channel prevents leaving.
        RoomId managedId = RoomId.NewVersion7();
        _chatStore.SeedRoom(
            new RoomRecord
            {
                OrganizationId = _organizationA,
                Id = managedId,
                Kind = RoomKind.PrivateChannel,
                Name = "class-10a",
                ManagedSource = "directory:class:10a",
                MemberCount = 1,
                CreatedBy = _adminA,
                CreatedAt = _time.GetUtcNow(),
            },
            new RoomMemberRecord
            {
                OrganizationId = _organizationA,
                RoomId = managedId,
                MemberId = _alice,
                Role = RoomMemberRole.Member,
                JoinedAt = _time.GetUtcNow(),
            });

        OpStatus leaveManaged = await _service
            .LeaveRoomAsync(CreateContext(_organizationA, _alice, OrganizationRole.Member, 11), managedId)
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Forbidden, leaveManaged);
    }

    [Fact]
    public async Task SendMessage_AssignsGaplessSeq_IsIdempotent_AndValidatesInlineQuoteReply()
    {
        OpenRoomResult dm = await _service
            .OpenDirectRoomAsync(CreateContext(_organizationA, _alice, OrganizationRole.Member, 101), _bob)
            .ConfigureAwait(true);

        OpenRoomResult otherChannel = await _service
            .CreateChannelAsync(
                CreateContext(_organizationA, _alice, OrganizationRole.Member, 101),
                new CreateChannelCommand { Kind = RoomKind.PublicChannel, Name = "other" })
            .ConfigureAwait(true);

        Guid clientMsg1 = Guid.CreateVersion7();
        SendMessageResult first = await _service
            .SendMessageAsync(
                CreateContext(_organizationA, _alice, OrganizationRole.Member, 101),
                new SendMessageCommand
                {
                    RoomId = dm.RoomId,
                    ClientMessageId = clientMsg1,
                    Body = "Chào Bob!",
                })
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, first.Status);
        Assert.Equal(1L, first.RoomSeq);
        _ = Assert.Single(_realtime.PublishedMessages);
        Assert.Equal(101UL, _realtime.PublishedMessages[0].ExcludeConnectionKey);

        // Idempotent retry returns the exact same ack and emits NO second realtime push.
        SendMessageResult retry = await _service
            .SendMessageAsync(
                CreateContext(_organizationA, _alice, OrganizationRole.Member, 101),
                new SendMessageCommand
                {
                    RoomId = dm.RoomId,
                    ClientMessageId = clientMsg1,
                    Body = "Chào Bob!",
                })
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, retry.Status);
        Assert.Equal(first.MessageId, retry.MessageId);
        Assert.Equal(first.RoomSeq, retry.RoomSeq);
        _ = Assert.Single(_realtime.PublishedMessages);

        // Cross-room inline quote-reply is rejected without burning a RoomSeq.
        SendMessageResult crossRoomReply = await _service
            .SendMessageAsync(
                CreateContext(_organizationA, _alice, OrganizationRole.Member, 101),
                new SendMessageCommand
                {
                    RoomId = otherChannel.RoomId,
                    ClientMessageId = Guid.CreateVersion7(),
                    ReplyToMessageId = first.MessageId,
                    Body = "Invalid cross-room quote",
                })
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Invalid, crossRoomReply.Status);

        // Same-room inline quote-reply succeeds and becomes RoomSeq 2.
        SendMessageResult validReply = await _service
            .SendMessageAsync(
                CreateContext(_organizationA, _bob, OrganizationRole.Member, 102),
                new SendMessageCommand
                {
                    RoomId = dm.RoomId,
                    ClientMessageId = Guid.CreateVersion7(),
                    ReplyToMessageId = first.MessageId,
                    Body = "Chào Alice!",
                })
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, validReply.Status);
        Assert.Equal(2L, validReply.RoomSeq);

        // Message larger than 8 KB UTF-8 is rejected.
        string oversized = new('a', ChatDomainPolicy.MaxMessageBodyUtf8Bytes + 1);
        Assert.True(Encoding.UTF8.GetByteCount(oversized) > ChatDomainPolicy.MaxMessageBodyUtf8Bytes);
        SendMessageResult tooLarge = await _service
            .SendMessageAsync(
                CreateContext(_organizationA, _alice, OrganizationRole.Member, 101),
                new SendMessageCommand
                {
                    RoomId = dm.RoomId,
                    ClientMessageId = Guid.CreateVersion7(),
                    Body = oversized,
                })
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Invalid, tooLarge.Status);
    }

    [Fact]
    public async Task MentionsNotificationOutbox_AndMarkRoomRead_EnforcePrivacyAndMonotonicity()
    {
        OpenRoomResult channel = await _service
            .CreateChannelAsync(
                CreateContext(_organizationA, _alice, OrganizationRole.Member, 101),
                new CreateChannelCommand
                {
                    Kind = RoomKind.PublicChannel,
                    Name = "general",
                    InitialMemberIds = [_bob],
                })
            .ConfigureAwait(true);

        SendMessageResult msg = await _service
            .SendMessageAsync(
                CreateContext(_organizationA, _alice, OrganizationRole.Member, 101),
                new SendMessageCommand
                {
                    RoomId = channel.RoomId,
                    ClientMessageId = Guid.CreateVersion7(),
                    Body = "Báo cáo mật không được vào push",
                    MentionIds = [_bob],
                })
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, msg.Status);

        IReadOnlyList<NotificationOutboxEntry> outbox = _chatStore.OutboxOf(_organizationA);
        NotificationOutboxEntry entry = Assert.Single(outbox);
        Assert.Equal(_bob, entry.MemberId);
        Assert.Equal(channel.RoomId, entry.RoomId);
        Assert.Equal(1L, entry.RoomSeq);
        Assert.Equal(NotificationReason.DirectMention, entry.Reason);

        SyncRoomsResult bobRoomsBefore = await _service
            .SyncRoomsAsync(CreateContext(_organizationA, _bob, OrganizationRole.Member, 102))
            .ConfigureAwait(true);
        RoomSummaryRecord bobSummaryBefore = Assert.Single(bobRoomsBefore.Rooms);
        Assert.Equal(1, bobSummaryBefore.MentionCount);
        Assert.Equal(1, bobSummaryBefore.UnreadCountCapped);

        // MarkRoomRead clamps above head and clears mention_count.
        OpStatus markRead = await _service
            .MarkRoomReadAsync(CreateContext(_organizationA, _bob, OrganizationRole.Member, 102), channel.RoomId, 999L)
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, markRead);

        SyncRoomsResult bobRoomsAfter = await _service
            .SyncRoomsAsync(CreateContext(_organizationA, _bob, OrganizationRole.Member, 102))
            .ConfigureAwait(true);
        RoomSummaryRecord bobSummaryAfter = Assert.Single(bobRoomsAfter.Rooms);
        Assert.Equal(1L, bobSummaryAfter.LastReadSeq);
        Assert.Equal(0, bobSummaryAfter.MentionCount);
        Assert.Equal(0, bobSummaryAfter.UnreadCountCapped);

        // Large channel (>= 500) forbids @all for regular members.
        RoomId largeRoomId = RoomId.NewVersion7();
        _chatStore.SeedRoom(
            new RoomRecord
            {
                OrganizationId = _organizationA,
                Id = largeRoomId,
                Kind = RoomKind.PublicChannel,
                Name = "all-school",
                MemberCount = ChatDomainPolicy.LargeChannelMemberThreshold,
                CreatedBy = _adminA,
                CreatedAt = _time.GetUtcNow(),
            },
            new RoomMemberRecord
            {
                OrganizationId = _organizationA,
                RoomId = largeRoomId,
                MemberId = _bob,
                Role = RoomMemberRole.Member,
                JoinedAt = _time.GetUtcNow(),
            });

        SendMessageResult memberMentionAll = await _service
            .SendMessageAsync(
                CreateContext(_organizationA, _bob, OrganizationRole.Member, 102),
                new SendMessageCommand
                {
                    RoomId = largeRoomId,
                    ClientMessageId = Guid.CreateVersion7(),
                    Body = "@all",
                    MentionAll = true,
                })
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Forbidden, memberMentionAll.Status);
    }

    [Fact]
    public async Task SyncRoom_LimitedAndHistoryPagination_AndCrossOrganizationIsolation_WorkAsExpected()
    {
        OpenRoomResult channel = await _service
            .CreateChannelAsync(
                CreateContext(_organizationA, _alice, OrganizationRole.Member, 101),
                new CreateChannelCommand { Kind = RoomKind.PublicChannel, Name = "sync-test" })
            .ConfigureAwait(true);

        for (int i = 1; i <= 5; i++)
        {
            SendMessageResult sent = await _service
                .SendMessageAsync(
                    CreateContext(_organizationA, _alice, OrganizationRole.Member, 101),
                    new SendMessageCommand
                    {
                        RoomId = channel.RoomId,
                        ClientMessageId = Guid.CreateVersion7(),
                        Body = $"Message {i}",
                    })
                .ConfigureAwait(true);
            Assert.Equal(i, sent.RoomSeq);
        }

        // Delta limit = 2 when 5 changes exist -> HasMore = true, returns newest 2 (seq 4, 5) in ascending order.
        SyncRoomResult limitedSync = await _service
            .SyncRoomAsync(CreateContext(_organizationA, _alice, OrganizationRole.Member, 101), channel.RoomId, sinceModSeq: 0, limit: 2)
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, limitedSync.Status);
        Assert.True(limitedSync.HasMore);
        Assert.Equal([4L, 5L], [.. limitedSync.Messages.Select(static m => m.RoomSeq)]);

        // Backfill older page before seq 4 with limit 2 -> HasMore = true (seq 1 exists), returns [2, 3].
        GetRoomHistoryResult history = await _service
            .GetRoomHistoryAsync(CreateContext(_organizationA, _alice, OrganizationRole.Member, 101), channel.RoomId, beforeRoomSeq: 4, limit: 2)
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, history.Status);
        Assert.True(history.HasMore);
        Assert.Equal([2L, 3L], [.. history.Messages.Select(static m => m.RoomSeq)]);

        // Cross-organization member Mallory in Organization B cannot read or write Organization A's room.
        SyncRoomResult crossOrganizationSync = await _service
            .SyncRoomAsync(CreateContext(_organizationB, _malloryB, OrganizationRole.Owner, 201), channel.RoomId, 0, 50)
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.NotFound, crossOrganizationSync.Status);
    }

    private void SeedMember(
        OrganizationId organizationId,
        MemberId memberId,
        string displayName,
        OrganizationRole role)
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

        _identityStore.EnsureSystemRolesSeededAsync(
            organizationId,
            SystemRoleCatalog.CreateSystemRoles(organizationId, now)).GetAwaiter().GetResult();

        string email = $"{memberId.Value:N}@nx.vn";
        string roleSlug = role switch
        {
            OrganizationRole.Owner => SystemRoleCatalog.OwnerSlug,
            OrganizationRole.Admin => SystemRoleCatalog.AdminSlug,
            OrganizationRole.Member => SystemRoleCatalog.MemberSlug,
            OrganizationRole.Guest => SystemRoleCatalog.GuestSlug,
            _ => SystemRoleCatalog.GuestSlug,
        };
        IReadOnlyList<OrganizationRoleDefinition> roles = _identityStore.ListOrganizationRolesAsync(organizationId).GetAwaiter().GetResult();
        RoleId roleId = roles.First(r => string.Equals(r.Slug, roleSlug, StringComparison.Ordinal)).Id;

        _identityStore.CreateProvisionedMemberAsync(
            organizationId,
            new MemberRecord
            {
                OrganizationId = organizationId,
                Id = memberId,
                DisplayName = displayName,
                EmailNormalized = email,
                Role = role,
                Status = MemberStatus.Active,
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

    private static RequestContext CreateContext(
        OrganizationId organizationId,
        MemberId memberId,
        OrganizationRole role,
        ulong connectionKey)
    {
        string targetSlug = role switch
        {
            OrganizationRole.Owner => SystemRoleCatalog.OwnerSlug,
            OrganizationRole.Admin => SystemRoleCatalog.AdminSlug,
            OrganizationRole.Guest => SystemRoleCatalog.GuestSlug,
            OrganizationRole.Member => SystemRoleCatalog.MemberSlug,
            _ => SystemRoleCatalog.MemberSlug,
        };
        IReadOnlyList<OrganizationRoleDefinition> systemRoles = SystemRoleCatalog.CreateSystemRoles(organizationId, DateTimeOffset.UtcNow);
        OrganizationRoleDefinition[] assigned = [.. systemRoles.Where(r => string.Equals(r.Slug, targetSlug, StringComparison.Ordinal))];
        EffectivePermissionSet permissions = EffectivePermissionSet.FromDefinitions(assigned);

        return new RequestContext(
            organizationId,
            memberId,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            role,
            OrganizationCapabilities.None,
            permissions,
            1,
            connectionKey,
            CancellationToken.None);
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
