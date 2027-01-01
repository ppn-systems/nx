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

public sealed class RoomReactionServiceTests
{
    private const string Like = "\U0001F44D";
    private const string Heart = "\u2764\uFE0F";
    private const string Laugh = "\U0001F606";

    private readonly InMemoryIdentityStore _identity = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero));
    private readonly InMemoryChatStore _chat;
    private readonly RecordingNotifier _notifier = new();
    private readonly RoomReactionService _service;

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly MemberId _alice = MemberId.NewVersion7();
    private readonly MemberId _bob = MemberId.NewVersion7();
    private readonly RoomId _publicRoom = RoomId.NewVersion7();
    private readonly RoomId _privateRoom = RoomId.NewVersion7();
    private readonly RoomId _archivedRoom = RoomId.NewVersion7();
    private readonly RoomId _readOnlyRoom = RoomId.NewVersion7();

    public RoomReactionServiceTests()
    {
        _chat = new InMemoryChatStore(_time, _identity);
        _service = new RoomReactionService(_chat, _chat, _notifier, _time, NullLogger.Instance);

        this.SeedMember(_alice, OrganizationRole.Member);
        this.SeedMember(_bob, OrganizationRole.Member);

        this.SeedRoom(_publicRoom, RoomKind.PublicChannel, null, RoomPostPolicy.AllMembers, (_alice, RoomMemberRole.Member), (_bob, RoomMemberRole.Member));
        this.SeedRoom(_privateRoom, RoomKind.PrivateChannel, null, RoomPostPolicy.AllMembers, (_alice, RoomMemberRole.Owner));
        this.SeedRoom(_archivedRoom, RoomKind.PublicChannel, _time.GetUtcNow(), RoomPostPolicy.AllMembers, (_alice, RoomMemberRole.Member));
        this.SeedRoom(_readOnlyRoom, RoomKind.PublicChannel, null, RoomPostPolicy.ModeratorsOnly, (_alice, RoomMemberRole.Owner), (_bob, RoomMemberRole.Member));
    }

    [Fact]
    public async Task SetReaction_ByRoomMember_ReturnsOkAndPublishesReactionsChangedKindWithNewModSeq()
    {
        MessageId id = this.SeedMessage(_publicRoom, _alice, 1);

        OpStatus status = await _service.SetReactionAsync(this.Context(_bob), _publicRoom, id, Like);

        Assert.Equal(OpStatus.Ok, status);
        (RoomTimelineEventKind kind, MessageRecord message, ulong? excluded) = Assert.Single(_notifier.Changed);
        Assert.Equal(RoomTimelineEventKind.MessageReactionsChanged, kind);
        Assert.Equal(2L, message.ModSeq);
        Assert.Equal(1L, message.RoomSeq);
        Assert.Null(excluded);
        Assert.Equal(2L, _chat.GetRoomLastSeq(_organization, _publicRoom));
    }

    [Fact]
    public async Task SetAndRemoveReaction_OnAHiddenMessage_LeaveTheMemberOut()
    {
        MessageId id = this.SeedMessage(_publicRoom, _alice, 1);
        Assert.Equal(HistoryHideOutcome.Changed, await _chat.HideMessageForMemberAsync(_organization, _publicRoom, _alice, id, _time.GetUtcNow()));

        Assert.Equal(OpStatus.Ok, await _service.SetReactionAsync(this.Context(_bob), _publicRoom, id, Like));
        Assert.Equal(OpStatus.Ok, await _service.RemoveReactionAsync(this.Context(_bob), _publicRoom, id));

        Assert.Equal(2, _notifier.HiddenFrom.Count);
        Assert.All(_notifier.HiddenFrom, hidden => Assert.Equal([_alice], hidden.MemberIds));
    }

    [Fact]
    public async Task SetReaction_SameEmojiTwice_SecondReturnsOkWithoutPublish()
    {
        MessageId id = this.SeedMessage(_publicRoom, _alice, 1);
        Assert.Equal(OpStatus.Ok, await _service.SetReactionAsync(this.Context(_bob), _publicRoom, id, Like));
        _notifier.Changed.Clear();

        OpStatus second = await _service.SetReactionAsync(this.Context(_bob), _publicRoom, id, Like);

        Assert.Equal(OpStatus.Ok, second);
        Assert.Empty(_notifier.Changed);
        Assert.Equal(2L, _chat.GetRoomLastSeq(_organization, _publicRoom));
    }

    [Fact]
    public async Task SetReaction_DifferentEmoji_ReplacesAndPublishesOnce()
    {
        MessageId id = this.SeedMessage(_publicRoom, _alice, 1);
        Assert.Equal(OpStatus.Ok, await _service.SetReactionAsync(this.Context(_bob), _publicRoom, id, Like));
        _notifier.Changed.Clear();

        OpStatus status = await _service.SetReactionAsync(this.Context(_bob), _publicRoom, id, Heart);

        Assert.Equal(OpStatus.Ok, status);
        (_, MessageRecord message, _) = Assert.Single(_notifier.Changed);
        MessageReactionSummary chip = Assert.Single(message.Reactions);
        Assert.Equal(Heart, chip.Emoji);
        Assert.Equal(1, chip.Count);
        Assert.Equal(1, _chat.CountReactionRows(_organization, _publicRoom, id));
        Assert.Equal(3L, message.ModSeq);
    }

    [Theory]
    [InlineData("")]
    [InlineData("x")]
    [InlineData("\U0001F44D\U0001F3FD")]
    [InlineData("\U0001F600")]
    public async Task SetReaction_EmojiOutsideAllowlist_ReturnsInvalid(string emoji)
    {
        MessageId id = this.SeedMessage(_publicRoom, _alice, 1);

        OpStatus status = await _service.SetReactionAsync(this.Context(_bob), _publicRoom, id, emoji);

        Assert.Equal(OpStatus.Invalid, status);
        Assert.Empty(_notifier.Changed);
        Assert.Equal(1L, _chat.GetRoomLastSeq(_organization, _publicRoom));
    }

    [Fact]
    public async Task SetReaction_BareHeart_IsStoredAsCanonicalHeart()
    {
        MessageId id = this.SeedMessage(_publicRoom, _alice, 1);

        OpStatus status = await _service.SetReactionAsync(this.Context(_bob), _publicRoom, id, "\u2764");

        Assert.Equal(OpStatus.Ok, status);
        (_, MessageRecord message, _) = Assert.Single(_notifier.Changed);
        Assert.Equal(Heart, Assert.Single(message.Reactions).Emoji);
    }

    [Fact]
    public async Task SetReaction_OnRecalledMessage_ReturnsConflictAndPublishesNothing()
    {
        MessageId id = this.SeedMessage(_publicRoom, _alice, 1, recalled: true);

        OpStatus status = await _service.SetReactionAsync(this.Context(_bob), _publicRoom, id, Like);

        Assert.Equal(OpStatus.Conflict, status);
        Assert.Empty(_notifier.Changed);
        Assert.Equal(1L, _chat.GetRoomLastSeq(_organization, _publicRoom));
    }

    [Fact]
    public async Task SetReaction_OnSystemMessage_ReturnsConflict()
    {
        MessageId id = this.SeedMessage(_publicRoom, _alice, 1, kind: MessageKind.System);

        OpStatus status = await _service.SetReactionAsync(this.Context(_bob), _publicRoom, id, Like);

        Assert.Equal(OpStatus.Conflict, status);
        Assert.Empty(_notifier.Changed);
    }

    [Fact]
    public async Task SetReaction_OnExpiredMessage_ReturnsConflict()
    {
        MessageId id = this.SeedMessage(_publicRoom, _alice, 1, expiresAt: _time.GetUtcNow().AddMinutes(-1));

        OpStatus status = await _service.SetReactionAsync(this.Context(_bob), _publicRoom, id, Like);

        Assert.Equal(OpStatus.Conflict, status);
        Assert.Empty(_notifier.Changed);
    }

    [Fact]
    public async Task SetReaction_InArchivedRoom_ReturnsNotFound()
    {
        MessageId id = this.SeedMessage(_archivedRoom, _alice, 1);

        OpStatus status = await _service.SetReactionAsync(this.Context(_alice), _archivedRoom, id, Like);

        Assert.Equal(OpStatus.NotFound, status);
        Assert.Empty(_notifier.Changed);
    }

    [Fact]
    public async Task RemoveReaction_InArchivedRoom_ReturnsNotFound()
    {
        MessageId id = this.SeedMessage(_archivedRoom, _alice, 1);

        OpStatus status = await _service.RemoveReactionAsync(this.Context(_alice), _archivedRoom, id);

        Assert.Equal(OpStatus.NotFound, status);
        Assert.Empty(_notifier.Changed);
    }

    [Fact]
    public async Task SetReaction_InReadOnlyRoomAsPlainMember_ReturnsOk()
    {
        MessageId id = this.SeedMessage(_readOnlyRoom, _alice, 1);

        OpStatus status = await _service.SetReactionAsync(this.Context(_bob), _readOnlyRoom, id, Like);

        Assert.Equal(OpStatus.Ok, status);
        _ = Assert.Single(_notifier.Changed);
    }

    [Fact]
    public async Task SetReaction_NonMemberOfPrivateRoom_ReturnsNotFound()
    {
        MessageId id = this.SeedMessage(_privateRoom, _alice, 1);

        OpStatus status = await _service.SetReactionAsync(this.Context(_bob), _privateRoom, id, Like);

        Assert.Equal(OpStatus.NotFound, status);
        Assert.Empty(_notifier.Changed);
    }

    [Fact]
    public async Task SetReaction_WithoutChatMessagePostPermission_ReturnsForbidden()
    {
        MessageId id = this.SeedMessage(_publicRoom, _alice, 1);

        OpStatus status = await _service.SetReactionAsync(this.Context(_bob, withoutPost: true), _publicRoom, id, Like);

        Assert.Equal(OpStatus.Forbidden, status);
        Assert.Empty(_notifier.Changed);
        Assert.Equal(1L, _chat.GetRoomLastSeq(_organization, _publicRoom));
    }

    [Fact]
    public async Task RemoveReaction_ExistingReaction_ReturnsOkAndPublishes()
    {
        MessageId id = this.SeedMessage(_publicRoom, _alice, 1);
        Assert.Equal(OpStatus.Ok, await _service.SetReactionAsync(this.Context(_bob), _publicRoom, id, Like));
        _notifier.Changed.Clear();

        OpStatus status = await _service.RemoveReactionAsync(this.Context(_bob), _publicRoom, id);

        Assert.Equal(OpStatus.Ok, status);
        (RoomTimelineEventKind kind, MessageRecord message, _) = Assert.Single(_notifier.Changed);
        Assert.Equal(RoomTimelineEventKind.MessageReactionsChanged, kind);
        Assert.Empty(message.Reactions);
        Assert.Equal(3L, message.ModSeq);
    }

    [Fact]
    public async Task RemoveReaction_NothingToRemove_ReturnsOkWithoutPublish()
    {
        MessageId id = this.SeedMessage(_publicRoom, _alice, 1);

        OpStatus status = await _service.RemoveReactionAsync(this.Context(_bob), _publicRoom, id);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Empty(_notifier.Changed);
        Assert.Equal(1L, _chat.GetRoomLastSeq(_organization, _publicRoom));
    }

    [Fact]
    public async Task RemoveReaction_NonMember_ReturnsNotFound()
    {
        MessageId id = this.SeedMessage(_privateRoom, _alice, 1);

        OpStatus status = await _service.RemoveReactionAsync(this.Context(_bob), _privateRoom, id);

        Assert.Equal(OpStatus.NotFound, status);
        Assert.Empty(_notifier.Changed);
    }

    [Fact]
    public async Task ReactionPublishedSnapshot_HasViewerNeutralFlagsAndReactorIds()
    {
        MessageId id = this.SeedMessage(_publicRoom, _alice, 1);
        Assert.Equal(OpStatus.Ok, await _service.SetReactionAsync(this.Context(_alice), _publicRoom, id, Like));
        Assert.Equal(OpStatus.Ok, await _service.SetReactionAsync(this.Context(_bob), _publicRoom, id, Like));
        Assert.Equal(OpStatus.Ok, await _service.SetReactionAsync(this.Context(_bob), _publicRoom, id, Laugh));

        (_, MessageRecord message, _) = _notifier.Changed[^1];

        Assert.Equal(2, message.Reactions.Count);
        MessageReactionSummary like = message.Reactions.Single(r => r.Emoji == Like);
        Assert.Equal(1, like.Count);
        Assert.False(like.ReactedByMe);
        Assert.Equal([_alice], like.ReactorIds);
        MessageReactionSummary laugh = message.Reactions.Single(r => r.Emoji == Laugh);
        Assert.False(laugh.ReactedByMe);
        Assert.Equal([_bob], laugh.ReactorIds);
    }

    private MessageId SeedMessage(
        RoomId roomId,
        MemberId sender,
        long seq,
        bool recalled = false,
        MessageKind kind = MessageKind.User,
        DateTimeOffset? expiresAt = null)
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
            Kind = kind,
            Body = recalled ? null : "hello",
            CreatedAt = _time.GetUtcNow(),
            RecalledAt = recalled ? _time.GetUtcNow() : null,
            ExpiresAt = expiresAt,
        });
        return id;
    }

    private void SeedRoom(RoomId roomId, RoomKind kind, DateTimeOffset? archivedAt, RoomPostPolicy policy, params (MemberId Member, RoomMemberRole Role)[] members)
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
                PostPolicy = policy,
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

    private RequestContext Context(MemberId memberId, bool withoutPost = false)
    {
        OrganizationRoleDefinition definition = SystemRoleCatalog.CreateSystemRoles(_organization, _time.GetUtcNow()).First(r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal));
        if (withoutPost)
        {
            definition = definition with { Permissions = [.. definition.Permissions.Where(p => !string.Equals(p, Permissions.ChatMessagePost, StringComparison.Ordinal))] };
        }

        return new RequestContext(
            _organization,
            memberId,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Member,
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
