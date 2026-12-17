// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Chat;
using Nx.Abstractions.Context;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Infrastructure.Identifiers;
using Xunit;

namespace Nx.Application.Tests;

public sealed class ChatRoomServiceTests
{
    private readonly InMemoryIdentityStore _identityStore = new();
    private readonly InMemoryChatStore _chatStore = new();
    private readonly RecordingRealtimePublisher _realtime = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero));
    private readonly ChatRoomService _service;

    private readonly OrganizationId _orgA = OrganizationId.NewVersion7();
    private readonly OrganizationId _orgB = OrganizationId.NewVersion7();
    private readonly MemberId _alice = MemberId.NewVersion7();
    private readonly MemberId _bob = MemberId.NewVersion7();
    private readonly MemberId _guest = MemberId.NewVersion7();
    private readonly MemberId _adminA = MemberId.NewVersion7();
    private readonly MemberId _malloryB = MemberId.NewVersion7();

    public ChatRoomServiceTests()
    {
        _service = new ChatRoomService(
            _chatStore,
            _identityStore,
            _realtime,
            new UuidV7IdGenerator(),
            _time,
            NullLogger<ChatRoomService>.Instance);

        this.SeedMember(_orgA, _alice, "Alice", OrganizationRole.Member);
        this.SeedMember(_orgA, _bob, "Bob", OrganizationRole.Member);
        this.SeedMember(_orgA, _guest, "Guest", OrganizationRole.Guest);
        this.SeedMember(_orgA, _adminA, "Admin A", OrganizationRole.Admin);
        this.SeedMember(_orgB, _malloryB, "Mallory B", OrganizationRole.Owner);
    }

    [Fact]
    public async Task OpenDirectRoom_IsCanonicalAcrossBothDirections_AndRejectsSelfOrCrossOrg()
    {
        OpenRoomResult aliceToBob = await _service
            .OpenDirectRoomAsync(CreateContext(_orgA, _alice, OrganizationRole.Member, 101), _bob)
            .ConfigureAwait(true);

        Assert.Equal(ChatOperationStatus.Ok, aliceToBob.Status);
        Assert.Equal(RoomKind.Direct, aliceToBob.Kind);
        Assert.True(aliceToBob.Created);

        OpenRoomResult bobToAlice = await _service
            .OpenDirectRoomAsync(CreateContext(_orgA, _bob, OrganizationRole.Member, 102), _alice)
            .ConfigureAwait(true);

        Assert.Equal(ChatOperationStatus.Ok, bobToAlice.Status);
        Assert.False(bobToAlice.Created);
        Assert.Equal(aliceToBob.RoomId, bobToAlice.RoomId);

        OpenRoomResult selfDm = await _service
            .OpenDirectRoomAsync(CreateContext(_orgA, _alice, OrganizationRole.Member, 101), _alice)
            .ConfigureAwait(true);
        Assert.Equal(ChatOperationStatus.Invalid, selfDm.Status);

        OpenRoomResult crossOrg = await _service
            .OpenDirectRoomAsync(CreateContext(_orgA, _alice, OrganizationRole.Member, 101), _malloryB)
            .ConfigureAwait(true);
        Assert.Equal(ChatOperationStatus.NotFound, crossOrg.Status);
    }

    [Fact]
    public async Task Channels_EnforceGuestPrivateVisibilityAndManagedLeaveRules()
    {
        OpenRoomResult guestCreate = await _service
            .CreateChannelAsync(
                CreateContext(_orgA, _guest, OrganizationRole.Guest, 10),
                new CreateChannelCommand { Kind = RoomKind.PublicChannel, Name = "guest-denied" })
            .ConfigureAwait(true);
        Assert.Equal(ChatOperationStatus.Forbidden, guestCreate.Status);

        OpenRoomResult privRoom = await _service
            .CreateChannelAsync(
                CreateContext(_orgA, _alice, OrganizationRole.Member, 11),
                new CreateChannelCommand { Kind = RoomKind.PrivateChannel, Name = "secret-team" })
            .ConfigureAwait(true);
        Assert.Equal(ChatOperationStatus.Ok, privRoom.Status);

        // Private channel is invisible (NotFound) to non-members, including Org Admins who are not in the room.
        ChatOperationStatus adminJoinAttempt = await _service
            .JoinPublicChannelAsync(CreateContext(_orgA, _adminA, OrganizationRole.Admin, 12), privRoom.RoomId)
            .ConfigureAwait(true);
        Assert.Equal(ChatOperationStatus.NotFound, adminJoinAttempt);

        SyncRoomResult nonMemberSync = await _service
            .SyncRoomAsync(CreateContext(_orgA, _bob, OrganizationRole.Member, 13), privRoom.RoomId, 0, 50)
            .ConfigureAwait(true);
        Assert.Equal(ChatOperationStatus.NotFound, nonMemberSync.Status);

        // Owner adds Bob to private channel -> Bob receives Joined event and can sync.
        ChatOperationStatus addBob = await _service
            .AddRoomMembersAsync(CreateContext(_orgA, _alice, OrganizationRole.Member, 11), privRoom.RoomId, [_bob])
            .ConfigureAwait(true);
        Assert.Equal(ChatOperationStatus.Ok, addBob);
        Assert.Contains(_realtime.ListEvents, e => e.MemberId == _bob && e.RoomId == privRoom.RoomId && e.Kind == RoomListChangeKind.Joined);

        // Managed channel prevents leaving.
        RoomId managedId = RoomId.NewVersion7();
        _chatStore.SeedRoom(
            new RoomRecord
            {
                OrganizationId = _orgA,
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
                OrganizationId = _orgA,
                RoomId = managedId,
                MemberId = _alice,
                Role = RoomMemberRole.Member,
                JoinedAt = _time.GetUtcNow(),
            });

        ChatOperationStatus leaveManaged = await _service
            .LeaveRoomAsync(CreateContext(_orgA, _alice, OrganizationRole.Member, 11), managedId)
            .ConfigureAwait(true);
        Assert.Equal(ChatOperationStatus.Forbidden, leaveManaged);
    }

    [Fact]
    public async Task SendMessage_AssignsGaplessSeq_IsIdempotent_AndValidatesInlineQuoteReply()
    {
        OpenRoomResult dm = await _service
            .OpenDirectRoomAsync(CreateContext(_orgA, _alice, OrganizationRole.Member, 101), _bob)
            .ConfigureAwait(true);

        OpenRoomResult otherChannel = await _service
            .CreateChannelAsync(
                CreateContext(_orgA, _alice, OrganizationRole.Member, 101),
                new CreateChannelCommand { Kind = RoomKind.PublicChannel, Name = "other" })
            .ConfigureAwait(true);

        Guid clientMsg1 = Guid.CreateVersion7();
        SendMessageResult first = await _service
            .SendMessageAsync(
                CreateContext(_orgA, _alice, OrganizationRole.Member, 101),
                new SendMessageCommand
                {
                    RoomId = dm.RoomId,
                    ClientMessageId = clientMsg1,
                    Body = "Chào Bob!",
                })
            .ConfigureAwait(true);

        Assert.Equal(ChatOperationStatus.Ok, first.Status);
        Assert.Equal(1L, first.RoomSeq);
        _ = Assert.Single(_realtime.PublishedMessages);
        Assert.Equal(101UL, _realtime.PublishedMessages[0].ExcludeConnectionKey);

        // Idempotent retry returns the exact same ack and emits NO second realtime push.
        SendMessageResult retry = await _service
            .SendMessageAsync(
                CreateContext(_orgA, _alice, OrganizationRole.Member, 101),
                new SendMessageCommand
                {
                    RoomId = dm.RoomId,
                    ClientMessageId = clientMsg1,
                    Body = "Chào Bob!",
                })
            .ConfigureAwait(true);

        Assert.Equal(ChatOperationStatus.Ok, retry.Status);
        Assert.Equal(first.MessageId, retry.MessageId);
        Assert.Equal(first.RoomSeq, retry.RoomSeq);
        _ = Assert.Single(_realtime.PublishedMessages);

        // Cross-room inline quote-reply is rejected without burning a RoomSeq.
        SendMessageResult crossRoomReply = await _service
            .SendMessageAsync(
                CreateContext(_orgA, _alice, OrganizationRole.Member, 101),
                new SendMessageCommand
                {
                    RoomId = otherChannel.RoomId,
                    ClientMessageId = Guid.CreateVersion7(),
                    ReplyToMessageId = first.MessageId,
                    Body = "Invalid cross-room quote",
                })
            .ConfigureAwait(true);
        Assert.Equal(ChatOperationStatus.Invalid, crossRoomReply.Status);

        // Same-room inline quote-reply succeeds and becomes RoomSeq 2.
        SendMessageResult validReply = await _service
            .SendMessageAsync(
                CreateContext(_orgA, _bob, OrganizationRole.Member, 102),
                new SendMessageCommand
                {
                    RoomId = dm.RoomId,
                    ClientMessageId = Guid.CreateVersion7(),
                    ReplyToMessageId = first.MessageId,
                    Body = "Chào Alice!",
                })
            .ConfigureAwait(true);
        Assert.Equal(ChatOperationStatus.Ok, validReply.Status);
        Assert.Equal(2L, validReply.RoomSeq);

        // Message larger than 8 KB UTF-8 is rejected.
        string oversized = new('a', ChatRoomService.MaxMessageBodyUtf8Bytes + 1);
        Assert.True(Encoding.UTF8.GetByteCount(oversized) > ChatRoomService.MaxMessageBodyUtf8Bytes);
        SendMessageResult tooLarge = await _service
            .SendMessageAsync(
                CreateContext(_orgA, _alice, OrganizationRole.Member, 101),
                new SendMessageCommand
                {
                    RoomId = dm.RoomId,
                    ClientMessageId = Guid.CreateVersion7(),
                    Body = oversized,
                })
            .ConfigureAwait(true);
        Assert.Equal(ChatOperationStatus.Invalid, tooLarge.Status);
    }

    [Fact]
    public async Task MentionsNotificationOutbox_AndMarkRoomRead_EnforcePrivacyAndMonotonicity()
    {
        OpenRoomResult channel = await _service
            .CreateChannelAsync(
                CreateContext(_orgA, _alice, OrganizationRole.Member, 101),
                new CreateChannelCommand
                {
                    Kind = RoomKind.PublicChannel,
                    Name = "general",
                    InitialMemberIds = [_bob],
                })
            .ConfigureAwait(true);

        SendMessageResult msg = await _service
            .SendMessageAsync(
                CreateContext(_orgA, _alice, OrganizationRole.Member, 101),
                new SendMessageCommand
                {
                    RoomId = channel.RoomId,
                    ClientMessageId = Guid.CreateVersion7(),
                    Body = "Báo cáo mật không được vào push",
                    MentionIds = [_bob],
                })
            .ConfigureAwait(true);
        Assert.Equal(ChatOperationStatus.Ok, msg.Status);

        IReadOnlyList<NotificationOutboxEntry> outbox = await _chatStore
            .ListNotificationOutboxAsync(_orgA, 20)
            .ConfigureAwait(true);
        NotificationOutboxEntry entry = Assert.Single(outbox);
        Assert.Equal(_bob, entry.MemberId);
        Assert.Equal(channel.RoomId, entry.RoomId);
        Assert.Equal(1L, entry.RoomSeq);
        Assert.Equal(NotificationReason.DirectMention, entry.Reason);

        SyncRoomsResult bobRoomsBefore = await _service
            .SyncRoomsAsync(CreateContext(_orgA, _bob, OrganizationRole.Member, 102))
            .ConfigureAwait(true);
        RoomSummaryRecord bobSummaryBefore = Assert.Single(bobRoomsBefore.Rooms);
        Assert.Equal(1, bobSummaryBefore.MentionCount);
        Assert.Equal(1, bobSummaryBefore.UnreadCountCapped);

        // MarkRoomRead clamps above head and clears mention_count.
        ChatOperationStatus markRead = await _service
            .MarkRoomReadAsync(CreateContext(_orgA, _bob, OrganizationRole.Member, 102), channel.RoomId, 999L)
            .ConfigureAwait(true);
        Assert.Equal(ChatOperationStatus.Ok, markRead);

        SyncRoomsResult bobRoomsAfter = await _service
            .SyncRoomsAsync(CreateContext(_orgA, _bob, OrganizationRole.Member, 102))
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
                OrganizationId = _orgA,
                Id = largeRoomId,
                Kind = RoomKind.PublicChannel,
                Name = "all-school",
                MemberCount = ChatRoomService.LargeChannelMemberThreshold,
                CreatedBy = _adminA,
                CreatedAt = _time.GetUtcNow(),
            },
            new RoomMemberRecord
            {
                OrganizationId = _orgA,
                RoomId = largeRoomId,
                MemberId = _bob,
                Role = RoomMemberRole.Member,
                JoinedAt = _time.GetUtcNow(),
            });

        SendMessageResult memberMentionAll = await _service
            .SendMessageAsync(
                CreateContext(_orgA, _bob, OrganizationRole.Member, 102),
                new SendMessageCommand
                {
                    RoomId = largeRoomId,
                    ClientMessageId = Guid.CreateVersion7(),
                    Body = "@all",
                    MentionAll = true,
                })
            .ConfigureAwait(true);
        Assert.Equal(ChatOperationStatus.Forbidden, memberMentionAll.Status);
    }

    [Fact]
    public async Task SyncRoom_LimitedAndHistoryPagination_AndCrossOrgIsolation_WorkAsExpected()
    {
        OpenRoomResult channel = await _service
            .CreateChannelAsync(
                CreateContext(_orgA, _alice, OrganizationRole.Member, 101),
                new CreateChannelCommand { Kind = RoomKind.PublicChannel, Name = "sync-test" })
            .ConfigureAwait(true);

        for (int i = 1; i <= 5; i++)
        {
            SendMessageResult sent = await _service
                .SendMessageAsync(
                    CreateContext(_orgA, _alice, OrganizationRole.Member, 101),
                    new SendMessageCommand
                    {
                        RoomId = channel.RoomId,
                        ClientMessageId = Guid.CreateVersion7(),
                        Body = $"Message {i}",
                    })
                .ConfigureAwait(true);
            Assert.Equal(i, sent.RoomSeq);
        }

        // Delta limit = 2 when 5 changes exist -> Limited = true, returns newest 2 (seq 4, 5) in ascending order.
        SyncRoomResult limitedSync = await _service
            .SyncRoomAsync(CreateContext(_orgA, _alice, OrganizationRole.Member, 101), channel.RoomId, sinceModSeq: 0, limit: 2)
            .ConfigureAwait(true);
        Assert.Equal(ChatOperationStatus.Ok, limitedSync.Status);
        Assert.True(limitedSync.Limited);
        Assert.Equal(5L, limitedSync.HeadSeq);
        Assert.Equal([4L, 5L], [.. limitedSync.Messages.Select(static m => m.RoomSeq)]);

        // Backfill older page before seq 4 with limit 2 -> HasMore = true (seq 1 exists), returns [2, 3].
        GetRoomHistoryResult history = await _service
            .GetRoomHistoryAsync(CreateContext(_orgA, _alice, OrganizationRole.Member, 101), channel.RoomId, beforeRoomSeq: 4, limit: 2)
            .ConfigureAwait(true);
        Assert.Equal(ChatOperationStatus.Ok, history.Status);
        Assert.True(history.HasMore);
        Assert.Equal([2L, 3L], [.. history.Messages.Select(static m => m.RoomSeq)]);

        // Cross-org member Mallory in Org B cannot read or write Org A's room.
        SyncRoomResult crossOrgSync = await _service
            .SyncRoomAsync(CreateContext(_orgB, _malloryB, OrganizationRole.Owner, 201), channel.RoomId, 0, 50)
            .ConfigureAwait(true);
        Assert.Equal(ChatOperationStatus.NotFound, crossOrgSync.Status);
    }

    private void SeedMember(
        OrganizationId orgId,
        MemberId memberId,
        string displayName,
        OrganizationRole role)
    {
        DateTimeOffset now = _time.GetUtcNow();
        _identityStore.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = orgId,
            Slug = $"slug-{orgId.Value:N}",
            Name = "Test Org",
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).GetAwaiter().GetResult();

        InviteId inviteId = InviteId.NewVersion7();
        string email = $"{memberId.Value:N}@nx.vn";

        _identityStore.CreateInvitedMemberAsync(
            orgId,
            new MemberRecord
            {
                OrganizationId = orgId,
                Id = memberId,
                DisplayName = displayName,
                EmailNormalized = email,
                Role = role,
                Status = MemberStatus.Invited,
                CreatedAt = now,
            },
            new AccountInviteRecord
            {
                OrganizationId = orgId,
                Id = inviteId,
                MemberId = memberId,
                EmailNormalized = email,
                TokenHash = Encoding.UTF8.GetBytes(email),
                ExpiresAt = now.AddDays(7),
                CreatedBy = memberId,
                CreatedAt = now,
            }).GetAwaiter().GetResult();

        _ = _identityStore.CompleteFirstSignInFromInviteAsync(
            orgId,
            inviteId,
            new ExternalIdentityRecord
            {
                Provider = IdentityProviderKind.Google,
                IssuerKey = "google",
                Subject = $"sub-{memberId.Value:N}",
                OrganizationId = orgId,
                MemberId = memberId,
                BoundAt = now,
                LastSeenAt = now,
            },
            new DeviceSessionRecord
            {
                OrganizationId = orgId,
                Id = DeviceSessionId.NewVersion7(),
                MemberId = memberId,
                DeviceId = Guid.NewGuid(),
                DeviceName = "Test",
                TokenHash = Encoding.UTF8.GetBytes($"tok-{memberId.Value:N}"),
                CreatedAt = now,
                LastSeenAt = now,
                IdleExpiresAt = now.AddDays(30),
                AbsoluteExpiresAt = now.AddDays(90),
            },
            new AuditLogEntry
            {
                OrganizationId = orgId,
                Id = Guid.CreateVersion7(),
                ActorMemberId = memberId,
                TargetMemberId = memberId,
                Action = AuditActionKind.InviteBound,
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
        public List<(OrganizationId OrgId, MessageRecord Message, ulong? ExcludeConnectionKey)> PublishedMessages { get; } = [];

        public List<(OrganizationId OrgId, MemberId MemberId, RoomId RoomId, RoomListChangeKind Kind, long LastReadSeq, int MentionCount)> ListEvents { get; } = [];

        public Task JoinAuthenticatedGroupsAsync(ulong connectionKey, OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task JoinRoomGroupsAsync(ulong connectionKey, OrganizationId organizationId, IReadOnlyList<RoomId> roomIds, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task AddMemberToRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task RemoveMemberFromRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, CancellationToken ct = default)
            => Task.CompletedTask;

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
            int metadataVersion = 0,
            CancellationToken ct = default)
        {
            this.ListEvents.Add((organizationId, memberId, roomId, changeKind, lastReadSeq, mentionCount));
            return Task.CompletedTask;
        }

        public Task DisconnectDeviceSessionAsync(OrganizationId organizationId, MemberId memberId, DeviceSessionId sessionId, SessionRevokeReason reason, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task DisconnectMemberAsync(OrganizationId organizationId, MemberId memberId, SessionRevokeReason reason, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task DisconnectOrganizationAsync(OrganizationId organizationId, SessionRevokeReason reason, CancellationToken ct = default)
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
