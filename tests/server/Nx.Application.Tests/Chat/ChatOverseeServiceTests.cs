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
using Nx.Application.Chat.Rooms;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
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

/// <summary>DB-free tests of the read-only audited oversee path: gating, scope, audit rows, tombstones, isolation and inertness.</summary>
public sealed class ChatOverseeServiceTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryChatStore _chat;
    private readonly CountingPublisher _realtime = new();
    private readonly ChatTestServices _service;
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Dictionary<RoomId, OrganizationId> _roomOrganizations = [];

    public ChatOverseeServiceTests()
    {
        _chat = new InMemoryChatStore(_time, _identity);
        _service = ChatRoomServiceComposer.Create(_chat, _identity, _realtime, _time);
    }

    [Fact]
    public async Task ListOverseeRooms_Auditor_ReturnsNonMemberChannelsOnly()
    {
        MemberId auditor = this.SeedMember(_organization, "Auditor");
        (RoomId publicRoom, _) = this.SeedRoom(_organization, RoomKind.PublicChannel, "pub");
        (RoomId privateRoom, _) = this.SeedRoom(_organization, RoomKind.PrivateChannel, "priv");
        (RoomId direct, _) = this.SeedRoom(_organization, RoomKind.Direct, null);
        (RoomId memberRoom, _) = this.SeedRoom(_organization, RoomKind.PublicChannel, "mine", extraMember: auditor);
        (RoomId otherOrganizationRoom, _) = this.SeedRoom(OrganizationId.NewVersion7(), RoomKind.PublicChannel, "foreign");

        OverseeRoomsResult result = await _service
            .ListOverseeRoomsAsync(this.Context(_organization, auditor, SystemRoleCatalog.AuditorSlug), RoomId.Empty, 50)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        Assert.False(result.HasMore);
        Assert.Equivalent(new[] { publicRoom, privateRoom }, result.Rooms.Select(static r => r.RoomId).ToArray());
        Assert.DoesNotContain(result.Rooms, r => r.RoomId == direct || r.RoomId == memberRoom || r.RoomId == otherOrganizationRoom);

        AuditLogEntry audit = Assert.Single(_chat.OverseeAuditSnapshot());
        Assert.Equal(AuditAction.ChatOverseeRoomsListed, audit.Action);
        Assert.Equal(auditor, audit.ActorMemberId);
        Assert.Contains("\"count\":2", audit.DetailJson, StringComparison.Ordinal);
        Assert.DoesNotContain("pub", audit.DetailJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ListOverseeRooms_MarksOnlyTheDeletedChannel()
    {
        MemberId auditor = this.SeedMember(_organization, "Auditor");
        (RoomId live, _) = this.SeedRoom(_organization, RoomKind.PublicChannel, "live");
        (RoomId deleted, List<MemberId> deletedMembers) = this.SeedRoom(_organization, RoomKind.PublicChannel, "deleted");
        (RoomId closed, List<MemberId> closedMembers) = this.SeedRoom(_organization, RoomKind.PrivateChannel, "closed");
        _ = await _chat.DeleteRoomAsync(_organization, deleted, deletedMembers[0], _time.GetUtcNow()).ConfigureAwait(true);
        _ = await _chat.SetClosedAsync(_organization, closed, closedMembers[0], true, _time.GetUtcNow()).ConfigureAwait(true);

        OverseeRoomsResult result = await _service
            .ListOverseeRoomsAsync(this.Context(_organization, auditor, SystemRoleCatalog.AuditorSlug), RoomId.Empty, 50)
            .ConfigureAwait(true);

        Assert.Equal(
            new Dictionary<RoomId, bool> { [live] = false, [deleted] = true, [closed] = false },
            result.Rooms.ToDictionary(static r => r.RoomId, static r => r.IsDeleted));
    }

    [Fact]
    public async Task ListOverseeRooms_WildcardOwnerWithoutOversee_IsForbiddenAndWritesNoAudit()
    {
        MemberId owner = this.SeedMember(_organization, "Owner");
        _ = this.SeedRoom(_organization, RoomKind.PublicChannel, "pub");

        OverseeRoomsResult result = await _service
            .ListOverseeRoomsAsync(this.Context(_organization, owner, SystemRoleCatalog.OwnerSlug), RoomId.Empty, 50)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, result.Status);
        Assert.Empty(result.Rooms);
        Assert.Empty(_chat.OverseeAuditSnapshot());
    }

    [Fact]
    public async Task ReadOverseeRoomHistory_Auditor_NonMemberPrivateChannel_ReturnsMessagesAndWritesExactlyOneAuditRow()
    {
        MemberId auditor = this.SeedMember(_organization, "Auditor");
        (RoomId room, List<MemberId> members) = this.SeedRoom(_organization, RoomKind.PrivateChannel, "secret-room-name");
        _ = await this.AppendAsync(room, members[0], "secret body one").ConfigureAwait(true);
        _ = await this.AppendAsync(room, members[0], "secret body two").ConfigureAwait(true);
        _ = await this.AppendAsync(room, members[0], "secret body three").ConfigureAwait(true);

        OverseeHistoryResult result = await _service
            .ReadOverseeRoomHistoryAsync(this.Context(_organization, auditor, SystemRoleCatalog.AuditorSlug), room, 0, 2)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        Assert.True(result.HasMore);
        Assert.Equal([2L, 3L], [.. result.Messages.Select(static m => m.RoomSeq)]);

        AuditLogEntry audit = Assert.Single(_chat.OverseeAuditSnapshot());
        Assert.Equal(AuditAction.ChatOverseeRoomRead, audit.Action);
        Assert.Equal(auditor, audit.ActorMemberId);
        Assert.Equal(AuditTargetKind.Room, audit.TargetKind);
        Assert.Equal(room.Value, audit.TargetId);
        Assert.NotNull(audit.DetailJson);
        Assert.Contains("\"count\"", audit.DetailJson, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", audit.DetailJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadOverseeHistory_ReturnsMessagesWithReactionChips()
    {
        MemberId auditor = this.SeedMember(_organization, "Auditor");
        (RoomId room, List<MemberId> members) = this.SeedRoom(_organization, RoomKind.PrivateChannel, "chips-room");
        MessageRecord message = await this.AppendAsync(room, members[0], "co phan ung").ConfigureAwait(true);
        _ = await _chat.SetReactionAsync(_organization, room, message.Id, members[0], "\U0001F44D", _time.GetUtcNow()).ConfigureAwait(true);

        OverseeHistoryResult result = await _service
            .ReadOverseeRoomHistoryAsync(this.Context(_organization, auditor, SystemRoleCatalog.AuditorSlug), room, 0, 50)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        MessageReactionSummary chip = Assert.Single(Assert.Single(result.Messages).Reactions);
        Assert.Equal(1, chip.Count);
        Assert.False(chip.ReactedByMe);
        Assert.Equal([members[0]], [.. chip.ReactorIds]);
    }

    [Fact]
    public async Task ReadOverseeRoomHistory_WildcardOwnerWithoutOversee_IsForbiddenAndWritesNoAudit()
    {
        MemberId owner = this.SeedMember(_organization, "Owner");
        (RoomId room, List<MemberId> members) = this.SeedRoom(_organization, RoomKind.PublicChannel, "pub");
        _ = await this.AppendAsync(room, members[0], "m").ConfigureAwait(true);

        OverseeHistoryResult result = await _service
            .ReadOverseeRoomHistoryAsync(this.Context(_organization, owner, SystemRoleCatalog.OwnerSlug), room, 0, 10)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, result.Status);
        Assert.Empty(result.Messages);
        Assert.Empty(_chat.OverseeAuditSnapshot());
    }

    [Fact]
    public async Task ReadOverseeRoomHistory_PlainMember_IsForbiddenAndWritesNoAudit()
    {
        MemberId plain = this.SeedMember(_organization, "Plain");
        (RoomId room, List<MemberId> members) = this.SeedRoom(_organization, RoomKind.PublicChannel, "pub");
        _ = await this.AppendAsync(room, members[0], "m").ConfigureAwait(true);

        OverseeHistoryResult result = await _service
            .ReadOverseeRoomHistoryAsync(this.Context(_organization, plain), room, 0, 10)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, result.Status);
        Assert.Empty(result.Messages);
        Assert.Empty(_chat.OverseeAuditSnapshot());
    }

    [Fact]
    public async Task ReadOverseeRoomHistory_DirectRoom_IsNotFoundAndWritesNoAudit()
    {
        MemberId auditor = this.SeedMember(_organization, "Auditor");
        (RoomId room, List<MemberId> members) = this.SeedRoom(_organization, RoomKind.Direct, null);
        _ = await this.AppendAsync(room, members[0], "dm").ConfigureAwait(true);

        OverseeHistoryResult result = await _service
            .ReadOverseeRoomHistoryAsync(this.Context(_organization, auditor, SystemRoleCatalog.AuditorSlug), room, 0, 10)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, result.Status);
        Assert.Empty(result.Messages);
        Assert.Empty(_chat.OverseeAuditSnapshot());
    }

    [Fact]
    public async Task ReadOverseeRoomHistory_CallerIsMember_IsConflict()
    {
        MemberId auditor = this.SeedMember(_organization, "Auditor");
        (RoomId room, List<MemberId> members) = this.SeedRoom(_organization, RoomKind.PublicChannel, "pub", extraMember: auditor);
        _ = await this.AppendAsync(room, members[0], "m").ConfigureAwait(true);

        OverseeHistoryResult result = await _service
            .ReadOverseeRoomHistoryAsync(this.Context(_organization, auditor, SystemRoleCatalog.AuditorSlug), room, 0, 10)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Conflict, result.Status);
        Assert.Empty(result.Messages);
        Assert.Empty(_chat.OverseeAuditSnapshot());
    }

    [Fact]
    public async Task ReadOverseeRoomHistory_RecalledAndExpiredRows_AreTombstoneAndHidden()
    {
        MemberId auditor = this.SeedMember(_organization, "Auditor");
        (RoomId room, List<MemberId> members) = this.SeedRoom(_organization, RoomKind.PublicChannel, "pub");
        _ = await this.AppendAsync(room, members[0], "visible").ConfigureAwait(true);
        _ = await this.AppendAsync(room, members[0], "recalled body").ConfigureAwait(true);
        _ = await this.AppendAsync(room, members[0], "expiring body", expiresAt: _time.GetUtcNow().AddMinutes(1)).ConfigureAwait(true);
        _chat.RewriteMessage(_organization, room, 2, m => m with { RecalledAt = _time.GetUtcNow(), Body = "leftover recalled text" });
        _time.Advance(TimeSpan.FromMinutes(2));

        OverseeHistoryResult result = await _service
            .ReadOverseeRoomHistoryAsync(this.Context(_organization, auditor, SystemRoleCatalog.AuditorSlug), room, 0, 10)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        Assert.Equal([1L, 2L], [.. result.Messages.Select(static m => m.RoomSeq)]);
        Assert.Equal("visible", result.Messages[0].Body);
        _ = Assert.NotNull(result.Messages[1].RecalledAt);
        Assert.Null(result.Messages[1].Body);
    }

    [Fact]
    public async Task ReadOverseeRoomHistory_CrossOrganizationRoomId_IsNotFound()
    {
        OrganizationId organizationA = _organization;
        OrganizationId organizationB = OrganizationId.NewVersion7();
        MemberId auditorB = this.SeedMember(organizationB, "Auditor B");
        (RoomId roomA, List<MemberId> membersA) = this.SeedRoom(organizationA, RoomKind.PublicChannel, "a");
        _ = await this.AppendAsync(roomA, membersA[0], "organization a secret").ConfigureAwait(true);
        OverseeSideEffects before = _chat.OverseeSideEffectSnapshot();

        OverseeHistoryResult result = await _service
            .ReadOverseeRoomHistoryAsync(this.Context(organizationB, auditorB, SystemRoleCatalog.AuditorSlug), roomA, 0, 10)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, result.Status);
        Assert.Empty(result.Messages);
        Assert.Empty(_chat.OverseeAuditSnapshot());
        OverseeSideEffects after = _chat.OverseeSideEffectSnapshot();
        Assert.Equal(before.MemberRows, after.MemberRows);
        Assert.Equal(before.OutboxRows, after.OutboxRows);
    }

    [Fact]
    public async Task ReadOverseeRoomHistory_AuditWriteFails_ReturnsNoMessages()
    {
        MemberId auditor = this.SeedMember(_organization, "Auditor");
        (RoomId room, List<MemberId> members) = this.SeedRoom(_organization, RoomKind.PublicChannel, "pub");
        _ = await this.AppendAsync(room, members[0], "must not leak").ConfigureAwait(true);
        _chat.OverseeAuditHook = static _ => throw new InvalidOperationException("audit insert failed");

        _ = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.ReadOverseeRoomHistoryAsync(this.Context(_organization, auditor, SystemRoleCatalog.AuditorSlug), room, 0, 10)).ConfigureAwait(true);

        Assert.Empty(_chat.OverseeAuditSnapshot());
    }

    [Fact]
    public async Task OverseeRead_DoesNotChangeReadStateMembershipOrOutbox()
    {
        MemberId auditor = this.SeedMember(_organization, "Auditor");
        (RoomId room, List<MemberId> members) = this.SeedRoom(_organization, RoomKind.PrivateChannel, "priv");
        _ = await this.AppendAsync(room, members[0], "m1").ConfigureAwait(true);
        _ = await this.AppendAsync(room, members[0], "m2", mentions: [members[1]]).ConfigureAwait(true);
        OverseeSideEffects before = _chat.OverseeSideEffectSnapshot();
        RequestContext context = this.Context(_organization, auditor, SystemRoleCatalog.AuditorSlug);

        _ = await _service.ListOverseeRoomsAsync(context, RoomId.Empty, 50).ConfigureAwait(true);
        _ = await _service.ReadOverseeRoomHistoryAsync(context, room, 0, 50).ConfigureAwait(true);
        _ = await _service.ReadOverseeRoomHistoryAsync(context, room, 0, 50).ConfigureAwait(true);

        OverseeSideEffects after = _chat.OverseeSideEffectSnapshot();
        Assert.Equal(before.MemberRows, after.MemberRows);
        Assert.Equal(before.OutboxRows, after.OutboxRows);
        Assert.Equal(before.ReadState.Count, after.ReadState.Count);
        foreach (KeyValuePair<(OrganizationId OrganizationId, RoomId RoomId, MemberId MemberId), (long LastReadSeq, int MentionCount)> kv in before.ReadState)
        {
            Assert.Equal(kv.Value, after.ReadState[kv.Key]);
        }

        Assert.DoesNotContain(after.ReadState.Keys, k => k.MemberId == auditor);
        Assert.Equal(2, _chat.OverseeAuditSnapshot().Count - 1);
    }

    [Fact]
    public async Task OverseeService_NeverTouchesRealtime()
    {
        MemberId auditor = this.SeedMember(_organization, "Auditor");
        (RoomId room, List<MemberId> members) = this.SeedRoom(_organization, RoomKind.PublicChannel, "pub");
        _ = await this.AppendAsync(room, members[0], "m").ConfigureAwait(true);
        int baseline = _realtime.Calls;

        RoomOverseeService standalone = new(_chat, _identity, _time);
        RequestContext context = this.Context(_organization, auditor, SystemRoleCatalog.AuditorSlug);
        _ = await standalone.ListOverseeRoomsAsync(context, RoomId.Empty, 10).ConfigureAwait(true);
        _ = await standalone.ReadOverseeRoomHistoryAsync(context, room, 0, 10).ConfigureAwait(true);
        _ = await _service.ListOverseeRoomsAsync(context, RoomId.Empty, 10).ConfigureAwait(true);
        _ = await _service.ReadOverseeRoomHistoryAsync(context, room, 0, 10).ConfigureAwait(true);

        Assert.Equal(baseline, _realtime.Calls);
        Assert.DoesNotContain(
            typeof(RoomOverseeService).GetConstructors().Single().GetParameters(),
            static p => p.ParameterType == typeof(IRealtimePublisher) || p.ParameterType == typeof(IConnectionGroupMembership));
    }

    [Fact]
    public async Task SendMessage_ByOverseerInNonMemberRoom_StillDenied()
    {
        MemberId auditor = this.SeedMember(_organization, "Auditor");
        (RoomId room, _) = this.SeedRoom(_organization, RoomKind.PublicChannel, "pub");

        SendMessageResult result = await _service.SendMessageAsync(
            this.Context(_organization, auditor, SystemRoleCatalog.AuditorSlug),
            new SendMessageCommand { RoomId = room, ClientMessageId = Guid.CreateVersion7(), Body = "hello" }).ConfigureAwait(true);

        Assert.NotEqual(OpStatus.Ok, result.Status);
        Assert.Empty(_chat.OverseeAuditSnapshot());
    }

    [Fact]
    public async Task MarkRoomRead_ByOverseerInNonMemberRoom_StillDenied()
    {
        MemberId auditor = this.SeedMember(_organization, "Auditor");
        (RoomId room, List<MemberId> members) = this.SeedRoom(_organization, RoomKind.PublicChannel, "pub");
        _ = await this.AppendAsync(room, members[0], "m").ConfigureAwait(true);

        OpStatus status = await _service.MarkRoomReadAsync(this.Context(_organization, auditor, SystemRoleCatalog.AuditorSlug), room, 1).ConfigureAwait(true);

        Assert.NotEqual(OpStatus.Ok, status);
    }

    private (RoomId Room, List<MemberId> Members) SeedRoom(OrganizationId organization, RoomKind kind, string? name, MemberId? extraMember = null)
    {
        DateTimeOffset now = _time.GetUtcNow();
        RoomId room = RoomId.NewVersion7();
        _roomOrganizations[room] = organization;
        List<MemberId> members = [];
        List<RoomMemberRecord> records = [];
        for (int i = 0; i < 2; i++)
        {
            MemberId id = this.SeedMember(organization, $"Member {i}");
            members.Add(id);
            records.Add(new RoomMemberRecord
            {
                OrganizationId = organization,
                RoomId = room,
                MemberId = id,
                Role = i == 0 ? RoomMemberRole.Owner : RoomMemberRole.Member,
                JoinedAt = now,
            });
        }

        if (extraMember is { } extra)
        {
            records.Add(new RoomMemberRecord { OrganizationId = organization, RoomId = room, MemberId = extra, JoinedAt = now });
        }

        _chat.SeedRoom(
            new RoomRecord
            {
                OrganizationId = organization,
                Id = room,
                Kind = kind,
                Name = name,
                CreatedBy = members[0],
                CreatedAt = now,
                MemberCount = records.Count,
            },
            [.. records]);
        return (room, members);
    }

    private async Task<MessageRecord> AppendAsync(
        RoomId room,
        MemberId sender,
        string body,
        IReadOnlyList<MemberId>? mentions = null,
        DateTimeOffset? expiresAt = null)
    {
        OrganizationId organization = _roomOrganizations[room];
        ChatStoreAppendResult result = await _chat.AppendMessageAsync(
            organization,
            new ChatStoreAppendRequest
            {
                RoomId = room,
                CandidateMessageId = MessageId.NewVersion7(),
                SenderId = sender,
                ClientMessageId = Guid.CreateVersion7(),
                Kind = MessageKind.User,
                Body = body,
                MentionAll = false,
                MentionIds = mentions ?? [],
                NowUtc = _time.GetUtcNow(),
                ExpiresAtUtc = expiresAt,
            }).ConfigureAwait(true);
        Assert.Equal(ChatStoreAppendStatus.Appended, result.Status);
        return result.Message!;
    }

    private MemberId SeedMember(OrganizationId organization, string displayName)
    {
        MemberId memberId = MemberId.NewVersion7();
        DateTimeOffset now = _time.GetUtcNow();
        _identity.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organization,
            Slug = $"slug-{organization.Value:N}",
            Name = "Test Organization",
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).GetAwaiter().GetResult();
        _identity.EnsureSystemRolesSeededAsync(organization, SystemRoleCatalog.CreateSystemRoles(organization, now)).GetAwaiter().GetResult();
        IReadOnlyList<OrganizationRoleDefinition> roles = _identity.ListOrganizationRolesAsync(organization).GetAwaiter().GetResult();
        RoleId roleId = roles.First(r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal)).Id;
        _identity.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
                Id = memberId,
                DisplayName = displayName,
                EmailNormalized = $"{memberId.Value:N}@nx.vn",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                PasswordHash = "test-hash",
                CreatedAt = now,
            },
            [new MemberRoleAssignment(roleId, null)],
            new AuditLogEntry
            {
                OrganizationId = organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = memberId,
                TargetMemberId = memberId,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = now,
            }).GetAwaiter().GetResult();
        return memberId;
    }

    private RequestContext Context(OrganizationId organization, MemberId memberId, string roleSlug = SystemRoleCatalog.MemberSlug)
    {
        IReadOnlyList<OrganizationRoleDefinition> systemRoles = SystemRoleCatalog.CreateSystemRoles(organization, _time.GetUtcNow());
        OrganizationRoleDefinition[] assigned = [.. systemRoles.Where(r => string.Equals(r.Slug, roleSlug, StringComparison.Ordinal))];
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

    private sealed class CountingPublisher : IRealtimePublisher
    {
        public Task PublishRoomMembersChangedAsync(OrganizationId organizationId, RoomId roomId, ulong? excludeConnectionKey = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishPollChangedAsync(OrganizationId organizationId, RoomId roomId, MessageId messageId, PollRecord poll, MessageHiddenMembers hiddenFrom, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishOwnPollVoteAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, MessageId messageId, PollRecord poll, ulong excludeConnectionKey, CancellationToken ct = default)
            => Task.CompletedTask;

        public IRoomGroupWatch WatchMemberRooms(OrganizationId organizationId, MemberId memberId) => NoRoomGroupWatch.Instance;

        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        private Task Hit()
        {
            _ = Interlocked.Increment(ref _calls);
            return Task.CompletedTask;
        }

        public Task JoinAuthenticatedGroupsAsync(ulong connectionKey, OrganizationId organizationId, MemberId memberId, CancellationToken ct = default) => this.Hit();

        public Task JoinRoomGroupsAsync(ulong connectionKey, OrganizationId organizationId, IReadOnlyList<RoomId> roomIds, CancellationToken ct = default) => this.Hit();

        public Task AddMemberToRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, CancellationToken ct = default) => this.Hit();

        public Task RemoveMemberFromRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, CancellationToken ct = default) => this.Hit();

        public Task PublishRoomMessageCreatedAsync(OrganizationId organizationId, MessageRecord message, ulong? excludeConnectionKey = null, CancellationToken ct = default) => this.Hit();
        public Task PublishRoomMessageChangedAsync(OrganizationId organizationId, MessageRecord message, MessageHiddenMembers hiddenFrom, RoomTimelineEventKind kind, ulong? excludeConnectionKey = null, CancellationToken ct = default) => this.Hit();


        public Task PublishRoomListChangedAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, RoomListChangeKind changeKind, long lastReadSeq = 0, int mentionCount = 0, CancellationToken ct = default) => this.Hit();

        public Task PublishConversationLabelsChangedAsync(OrganizationId organizationId, MemberId memberId, IReadOnlyList<ConversationLabelRecord> labels, ulong? excludeConnectionKey = null, CancellationToken ct = default) => this.Hit();

        public Task PublishContactsChangedAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default) => this.Hit();

        public Task DisconnectDeviceSessionAsync(OrganizationId organizationId, MemberId memberId, DeviceSessionId sessionId, SessionRevokeReason reason, CancellationToken ct = default) => this.Hit();

        public Task DisconnectMemberAsync(OrganizationId organizationId, MemberId memberId, SessionRevokeReason reason, CancellationToken ct = default) => this.Hit();

        public Task NotifyMemberPermissionsChangedAsync(OrganizationId organizationId, MemberId memberId, EffectivePermissionSet permissions, int permissionEpoch, CancellationToken ct = default) => this.Hit();
    }
}
