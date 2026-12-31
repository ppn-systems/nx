// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat.Messages;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Chat;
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

namespace Nx.Application.Tests.Chat.Messages;

public sealed class RoomMessageActionServiceTests
{
    private const string OriginalBody = "original secret text";

    private readonly InMemoryIdentityStore _identity = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero));
    private readonly InMemoryChatStore _chat;
    private readonly RecordingNotifier _notifier = new();
    private readonly RoomMessageActionService _service;

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly MemberId _alice = MemberId.NewVersion7();
    private readonly MemberId _bob = MemberId.NewVersion7();
    private readonly MemberId _moderator = MemberId.NewVersion7();
    private readonly MemberId _admin = MemberId.NewVersion7();
    private readonly RoomId _publicRoom = RoomId.NewVersion7();
    private readonly RoomId _privateRoom = RoomId.NewVersion7();
    private readonly RoomId _archivedRoom = RoomId.NewVersion7();

    public RoomMessageActionServiceTests()
    {
        _chat = new InMemoryChatStore(_time, _identity);
        _service = new RoomMessageActionService(_chat, _chat, _notifier, _time, NullLogger.Instance);

        this.SeedMember(_alice, OrganizationRole.Member);
        this.SeedMember(_bob, OrganizationRole.Member);
        this.SeedMember(_moderator, OrganizationRole.Member);
        this.SeedMember(_admin, OrganizationRole.Admin);

        this.SeedRoom(_publicRoom, RoomKind.PublicChannel, null, (_alice, RoomMemberRole.Member), (_bob, RoomMemberRole.Member), (_moderator, RoomMemberRole.Moderator));
        this.SeedRoom(_privateRoom, RoomKind.PrivateChannel, null, (_alice, RoomMemberRole.Owner));
        this.SeedRoom(_archivedRoom, RoomKind.PublicChannel, _time.GetUtcNow(), (_alice, RoomMemberRole.Member));
    }

    [Fact]
    public async Task EditMessage_ByAuthor_ReturnsOkAndPublishesEditedKindWithNewModSeq()
    {
        MessageId id = this.SeedMessage(_publicRoom, _alice, 1);

        OpStatus status = await _service.EditMessageAsync(this.Context(_alice), _publicRoom, id, "edited text");

        Assert.Equal(OpStatus.Ok, status);
        (RoomTimelineEventKind kind, MessageRecord message, ulong? excluded) = Assert.Single(_notifier.Changed);
        Assert.Equal(RoomTimelineEventKind.MessageEdited, kind);
        Assert.Equal(2L, message.ModSeq);
        Assert.Equal(1L, message.RoomSeq);
        Assert.Equal("edited text", message.Body);
        _ = Assert.NotNull(message.EditedAt);
        Assert.Null(excluded);
        Assert.Equal(2L, _chat.GetRoomLastSeq(_organization, _publicRoom));
    }

    [Fact]
    public async Task EditAndRecall_OfAHiddenMessage_LeaveTheMemberOutOfTheEditOnly()
    {
        MessageId id = this.SeedMessage(_publicRoom, _alice, 1);
        Assert.Equal(HistoryHideOutcome.Changed, await _chat.HideMessageForMemberAsync(_organization, _publicRoom, _bob, id, _time.GetUtcNow()));

        Assert.Equal(OpStatus.Ok, await _service.EditMessageAsync(this.Context(_alice), _publicRoom, id, "edited text"));
        Assert.Equal(OpStatus.Ok, await _service.RecallMessageAsync(this.Context(_alice), _publicRoom, id));

        Assert.Equal([_bob], _notifier.HiddenFrom[0].MemberIds);
        Assert.Empty(_notifier.HiddenFrom[1].MemberIds);
    }

    [Fact]
    public async Task EditMessage_ByAnotherMember_ReturnsForbiddenAndPublishesNothing()
    {
        MessageId id = this.SeedMessage(_publicRoom, _alice, 1);

        OpStatus status = await _service.EditMessageAsync(this.Context(_bob), _publicRoom, id, "hijack");

        Assert.Equal(OpStatus.Forbidden, status);
        Assert.Empty(_notifier.Changed);
        Assert.Equal(OriginalBody, _chat.GetStoredMessage(_organization, _publicRoom, id)!.Body);
    }

    public enum PostingBlock
    {
        ModeratorsOnlyRoom,
        NoSendPermission,
        NoPostPermission,
        DirectStranger,
    }

    [Theory]
    [InlineData(PostingBlock.ModeratorsOnlyRoom)]
    [InlineData(PostingBlock.NoSendPermission)]
    [InlineData(PostingBlock.NoPostPermission)]
    [InlineData(PostingBlock.DirectStranger)]
    public async Task EditMessage_WhenTheAuthorMayNoLongerPost_IsForbiddenAndRecallStillWorks(PostingBlock block)
    {
        (RoomId room, bool withoutPost) = await this.BlockAsync(block).ConfigureAwait(true);
        MessageId id = this.SeedMessage(room, _alice, 1);

        OpStatus edit = await _service.EditMessageAsync(this.Context(_alice, withoutPost: withoutPost), room, id, "new text");

        Assert.Equal(OpStatus.Forbidden, edit);
        Assert.Empty(_notifier.Changed);
        MessageRecord stored = _chat.GetStoredMessage(_organization, room, id)!;
        Assert.Equal(OriginalBody, stored.Body);
        Assert.Equal(1L, stored.ModSeq);
        Assert.Equal(1L, _chat.GetRoomLastSeq(_organization, room));

        Assert.Equal(OpStatus.Ok, await _service.RecallMessageAsync(this.Context(_alice, withoutPost: withoutPost), room, id));
    }

    [Theory]
    [InlineData(PostingBlock.ModeratorsOnlyRoom)]
    [InlineData(PostingBlock.NoSendPermission)]
    public async Task EditMessage_ByModeratorOfARestrictedRoom_Succeeds(PostingBlock block)
    {
        (RoomId room, _) = await this.BlockAsync(block).ConfigureAwait(true);
        MessageId id = this.SeedMessage(room, _moderator, 1);

        Assert.Equal(OpStatus.Ok, await _service.EditMessageAsync(this.Context(_moderator), room, id, "new text"));
    }

    [Fact]
    public async Task EditMessage_ByAFriendInADirectRoom_Succeeds()
    {
        (RoomId room, _) = await this.BlockAsync(PostingBlock.DirectStranger).ConfigureAwait(true);
        _chat.SeedFriendship(_organization, _alice, _bob, _time.GetUtcNow());
        MessageId id = this.SeedMessage(room, _alice, 1);

        Assert.Equal(OpStatus.Ok, await _service.EditMessageAsync(this.Context(_alice), room, id, "new text"));
    }

    [Fact]
    public async Task EditMessage_SameBody_ReturnsOkWithoutPublishOrSeqConsumption()
    {
        MessageId id = this.SeedMessage(_publicRoom, _alice, 1);
        long before = _chat.GetRoomLastSeq(_organization, _publicRoom);

        OpStatus status = await _service.EditMessageAsync(this.Context(_alice), _publicRoom, id, OriginalBody);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Empty(_notifier.Changed);
        Assert.Equal(before, _chat.GetRoomLastSeq(_organization, _publicRoom));
    }

    [Fact]
    public async Task EditMessage_OnRecalledMessage_ReturnsConflict()
    {
        MessageId id = this.SeedMessage(_publicRoom, _alice, 1);
        Assert.Equal(OpStatus.Ok, await _service.RecallMessageAsync(this.Context(_alice), _publicRoom, id));
        _notifier.Changed.Clear();

        OpStatus status = await _service.EditMessageAsync(this.Context(_alice), _publicRoom, id, "too late");

        Assert.Equal(OpStatus.Conflict, status);
        Assert.Empty(_notifier.Changed);
    }

    [Fact]
    public async Task EditMessage_OnAttachmentMessage_ReturnsConflict()
    {
        MessageId id = this.SeedMessage(_publicRoom, _alice, 1, attachment: true);

        OpStatus status = await _service.EditMessageAsync(this.Context(_alice), _publicRoom, id, "caption change");

        Assert.Equal(OpStatus.Conflict, status);
        Assert.Empty(_notifier.Changed);
    }

    [Fact]
    public async Task EditMessage_WhitespaceBody_ReturnsInvalid()
    {
        MessageId id = this.SeedMessage(_publicRoom, _alice, 1);

        OpStatus status = await _service.EditMessageAsync(this.Context(_alice), _publicRoom, id, "   ");

        Assert.Equal(OpStatus.Invalid, status);
        Assert.Empty(_notifier.Changed);
    }

    [Fact]
    public async Task EditMessage_InArchivedRoom_ReturnsNotFound()
    {
        MessageId id = this.SeedMessage(_archivedRoom, _alice, 1);

        OpStatus status = await _service.EditMessageAsync(this.Context(_alice), _archivedRoom, id, "edit");

        Assert.Equal(OpStatus.NotFound, status);
        Assert.Empty(_notifier.Changed);
    }

    [Fact]
    public async Task EditMessage_NonMemberOfPrivateRoom_ReturnsNotFound()
    {
        MessageId id = this.SeedMessage(_privateRoom, _alice, 1);

        OpStatus status = await _service.EditMessageAsync(this.Context(_bob), _privateRoom, id, "edit");

        Assert.Equal(OpStatus.NotFound, status);
        Assert.Empty(_notifier.Changed);
    }

    [Fact]
    public async Task RecallMessage_ByAuthorWithin24h_ReturnsOkAndPublishesRecalledKind()
    {
        MessageId id = this.SeedMessage(_publicRoom, _alice, 1);
        _time.Advance(TimeSpan.FromHours(23));

        OpStatus status = await _service.RecallMessageAsync(this.Context(_alice), _publicRoom, id);

        Assert.Equal(OpStatus.Ok, status);
        (RoomTimelineEventKind kind, MessageRecord message, _) = Assert.Single(_notifier.Changed);
        Assert.Equal(RoomTimelineEventKind.MessageRecalled, kind);
        _ = Assert.NotNull(message.RecalledAt);
        Assert.Equal(2L, message.ModSeq);
    }

    [Fact]
    public async Task RecallMessage_ByAuthorAfter24h_ReturnsForbidden()
    {
        MessageId id = this.SeedMessage(_publicRoom, _alice, 1);
        _time.Advance(ChatDomainPolicy.AuthorRecallWindow + TimeSpan.FromMinutes(1));

        OpStatus status = await _service.RecallMessageAsync(this.Context(_alice), _publicRoom, id);

        Assert.Equal(OpStatus.Forbidden, status);
        Assert.Empty(_notifier.Changed);
        Assert.Null(_chat.GetStoredMessage(_organization, _publicRoom, id)!.RecalledAt);
    }

    [Fact]
    public async Task RecallMessage_ModeratorWithDeleteAnyButWithoutDeleteOwn_ReturnsOk()
    {
        MessageId id = this.SeedMessage(_publicRoom, _alice, 1);

        OpStatus status = await _service.RecallMessageAsync(this.Context(_moderator, canDeleteAny: true, withoutDeleteOwn: true), _publicRoom, id);

        Assert.Equal(OpStatus.Ok, status);
    }

    [Fact]
    public async Task RecallMessage_ByModeratorAfter24h_ReturnsOk()
    {
        MessageId id = this.SeedMessage(_publicRoom, _alice, 1);
        _time.Advance(TimeSpan.FromDays(10));

        OpStatus status = await _service.RecallMessageAsync(this.Context(_moderator, canDeleteAny: true), _publicRoom, id);

        Assert.Equal(OpStatus.Ok, status);
        _ = Assert.Single(_notifier.Changed);
    }

    [Fact]
    public async Task RecallMessage_ByOrganizationAdminNotInRoom_ReturnsNotFound()
    {
        MessageId id = this.SeedMessage(_privateRoom, _alice, 1);

        OpStatus status = await _service.RecallMessageAsync(this.Context(_admin, canDeleteAny: true), _privateRoom, id);

        Assert.Equal(OpStatus.NotFound, status);
        Assert.Empty(_notifier.Changed);
        Assert.Null(_chat.GetStoredMessage(_organization, _privateRoom, id)!.RecalledAt);
    }

    [Fact]
    public async Task RecallMessage_ByPlainMemberOfAnotherSendersMessage_ReturnsForbidden()
    {
        MessageId id = this.SeedMessage(_publicRoom, _alice, 1);

        OpStatus status = await _service.RecallMessageAsync(this.Context(_bob), _publicRoom, id);

        Assert.Equal(OpStatus.Forbidden, status);
        Assert.Empty(_notifier.Changed);
    }

    [Fact]
    public async Task RecallMessage_Twice_SecondReturnsOkWithoutPublish()
    {
        MessageId id = this.SeedMessage(_publicRoom, _alice, 1);
        Assert.Equal(OpStatus.Ok, await _service.RecallMessageAsync(this.Context(_alice), _publicRoom, id));
        long headAfterFirst = _chat.GetRoomLastSeq(_organization, _publicRoom);

        OpStatus second = await _service.RecallMessageAsync(this.Context(_alice), _publicRoom, id);

        Assert.Equal(OpStatus.Ok, second);
        _ = Assert.Single(_notifier.Changed);
        Assert.Equal(headAfterFirst, _chat.GetRoomLastSeq(_organization, _publicRoom));
    }

    [Fact]
    public async Task RecallMessage_PublishedSnapshot_HasNoBodyAndNoAttachmentFields()
    {
        MessageId id = this.SeedMessage(_publicRoom, _alice, 1, attachment: true);

        Assert.Equal(OpStatus.Ok, await _service.RecallMessageAsync(this.Context(_alice), _publicRoom, id));

        (_, MessageRecord snapshot, _) = Assert.Single(_notifier.Changed);
        Assert.Null(snapshot.Body);
        Assert.Null(snapshot.AttachmentObjectId);
        Assert.Equal(string.Empty, snapshot.AttachmentFileName);
        Assert.Equal(string.Empty, snapshot.AttachmentContentType);
        Assert.Equal(0L, snapshot.AttachmentSizeBytes);
        Assert.Null(snapshot.PinnedAt);
        _ = Assert.NotNull(snapshot.RecalledAt);
    }

    private async Task<(RoomId Room, bool WithoutPost)> BlockAsync(PostingBlock block)
    {
        if (block == PostingBlock.NoPostPermission)
        {
            return (_publicRoom, true);
        }

        if (block == PostingBlock.DirectStranger)
        {
            (MemberId low, MemberId high) = ChatDomainPolicy.OrderDirectPairCanonical(_alice, _bob);
            (RoomRecord direct, _) = await _chat.OpenOrCreateDirectRoomAsync(_organization, RoomId.NewVersion7(), _alice, low, high, _time.GetUtcNow()).ConfigureAwait(true);
            await _chat.SetAllowStrangerMessagesAsync(_organization, _bob, false).ConfigureAwait(true);
            return (direct.Id, false);
        }

        RoomId room = RoomId.NewVersion7();
        this.SeedRoom(
            room,
            RoomKind.PublicChannel,
            null,
            block == PostingBlock.ModeratorsOnlyRoom ? RoomPostPolicy.ModeratorsOnly : RoomPostPolicy.AllMembers,
            block == PostingBlock.NoSendPermission ? RoomMemberPermissions.All & ~RoomMemberPermissions.SendMessages : RoomMemberPermissions.All,
            (_alice, RoomMemberRole.Member),
            (_moderator, RoomMemberRole.Moderator));
        return (room, false);
    }

    private MessageId SeedMessage(RoomId roomId, MemberId sender, long seq, bool attachment = false)
    {
        MessageId id = MessageId.NewVersion7();
        _chat.SeedMessage(new MessageRecord
        {
            OrganizationId = _organization,
            Id = id,
            RoomId = roomId,
            RoomSeq = seq,
            ModSeq = seq,
            SenderId = sender,
            Kind = MessageKind.User,
            Body = OriginalBody,
            CreatedAt = _time.GetUtcNow(),
            AttachmentObjectId = attachment ? StorageObjectId.NewVersion7() : null,
            AttachmentFileName = attachment ? "plan.pdf" : string.Empty,
            AttachmentContentType = attachment ? "application/pdf" : string.Empty,
            AttachmentSizeBytes = attachment ? 1024 : 0,
        });
        return id;
    }

    private void SeedRoom(RoomId roomId, RoomKind kind, DateTimeOffset? archivedAt, params (MemberId Member, RoomMemberRole Role)[] members)
        => this.SeedRoom(roomId, kind, archivedAt, RoomPostPolicy.AllMembers, RoomMemberPermissions.All, members);

    private void SeedRoom(RoomId roomId, RoomKind kind, DateTimeOffset? archivedAt, RoomPostPolicy postPolicy, RoomMemberPermissions memberPermissions, params (MemberId Member, RoomMemberRole Role)[] members)
    {
        _chat.SeedRoom(
            new RoomRecord
            {
                OrganizationId = _organization,
                Id = roomId,
                Kind = kind,
                Name = "room",
                MemberCount = members.Length,
                CreatedBy = _alice,
                CreatedAt = _time.GetUtcNow(),
                ArchivedAt = archivedAt,
                PostPolicy = postPolicy,
                MemberPermissions = memberPermissions,
            },
            [.. members.Select(m => new RoomMemberRecord { OrganizationId = _organization, RoomId = roomId, MemberId = m.Member, Role = m.Role, JoinedAt = _time.GetUtcNow() })]);
    }

    private void SeedMember(MemberId memberId, OrganizationRole role)
    {
        DateTimeOffset now = _time.GetUtcNow();
        _identity.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = _organization,
            Slug = $"slug-{_organization.Value:N}",
            Name = "Test Organization",
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).GetAwaiter().GetResult();
        _identity.EnsureSystemRolesSeededAsync(_organization, SystemRoleCatalog.CreateSystemRoles(_organization, now)).GetAwaiter().GetResult();

        string slug = role == OrganizationRole.Admin ? SystemRoleCatalog.AdminSlug : SystemRoleCatalog.MemberSlug;
        IReadOnlyList<OrganizationRoleDefinition> roles = _identity.ListOrganizationRolesAsync(_organization).GetAwaiter().GetResult();
        RoleId roleId = roles.First(r => string.Equals(r.Slug, slug, StringComparison.Ordinal)).Id;
        _identity.CreateProvisionedMemberAsync(
            _organization,
            new MemberRecord
            {
                OrganizationId = _organization,
                Id = memberId,
                DisplayName = "member",
                EmailNormalized = $"{memberId.Value:N}@nx.vn",
                Role = role,
                Status = MemberStatus.Active,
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
    }

    private RequestContext Context(MemberId memberId, bool canDeleteAny = false, bool withoutDeleteOwn = false, bool withoutPost = false)
    {
        OrganizationRole role = memberId == _admin ? OrganizationRole.Admin : OrganizationRole.Member;
        string slug = role == OrganizationRole.Admin ? SystemRoleCatalog.AdminSlug : SystemRoleCatalog.MemberSlug;
        OrganizationRoleDefinition definition = SystemRoleCatalog.CreateSystemRoles(_organization, _time.GetUtcNow()).First(r => string.Equals(r.Slug, slug, StringComparison.Ordinal));
        if (canDeleteAny && !definition.Permissions.Contains(Permissions.ChatMessageDeleteAny))
        {
            // The system Member role does not grant delete_any; a custom role does.
            definition = definition with { Permissions = [.. definition.Permissions, Permissions.ChatMessageDeleteAny] };
        }

        if (withoutDeleteOwn)
        {
            definition = definition with { Permissions = [.. definition.Permissions.Where(p => !string.Equals(p, Permissions.ChatMessageDeleteOwn, StringComparison.Ordinal))] };
        }

        if (withoutPost)
        {
            definition = definition with { Permissions = [.. definition.Permissions.Where(p => !string.Equals(p, Permissions.ChatMessagePost, StringComparison.Ordinal))] };
        }

        return new RequestContext(
            _organization,
            memberId,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            role,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions([definition]),
            1,
            101,
            CancellationToken.None);
    }

    private sealed class RecordingNotifier : IChatRealtimeNotifier
    {
        public Task PublishRoomMembersChangedAsync(OrganizationId organizationId, RoomId roomId, ulong? excludeConnectionKey = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public List<MessageHiddenMembers> HiddenFrom { get; } = [];

        public List<(RoomTimelineEventKind Kind, MessageRecord Message, ulong? Excluded)> Changed { get; } = [];

        public Task PublishRoomMessageCreatedAsync(OrganizationId organizationId, MessageRecord message, ulong? excludeConnectionKey = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishRoomMessageChangedAsync(OrganizationId organizationId, MessageRecord message, MessageHiddenMembers hiddenFrom, RoomTimelineEventKind kind, ulong? excludeConnectionKey = null, CancellationToken ct = default)
        {
            this.Changed.Add((kind, message, excludeConnectionKey));
            this.HiddenFrom.Add(hiddenFrom);
            return Task.CompletedTask;
        }

        public Task PublishRoomListChangedAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, RoomListChangeKind changeKind, long lastReadSeq = 0, int mentionCount = 0, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishConversationLabelsChangedAsync(OrganizationId organizationId, MemberId memberId, IReadOnlyList<ConversationLabelRecord> labels, ulong? excludeConnectionKey = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishContactsChangedAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
