// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Chat.Messages;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat.Messages;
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

namespace Nx.Application.Tests.Chat.Messages.Reading;

/// <summary>
/// The service on the in-memory double: cleared and expired messages stay out of delta and history pages, with exact
/// <c>HasMore</c>, even when the store returns them.
/// </summary>
public sealed class ChatReadVisibilityTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryChatStore _chat;
    private readonly NullPublisher _realtime = new();
    private readonly ChatTestServices _service;
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();

    public ChatReadVisibilityTests()
    {
        _chat = new InMemoryChatStore(_time, _identity);
        _service = ChatTestServicesFactory.Create(_chat, _identity, _realtime, _time);
    }

    [Fact]
    public async Task SyncRoom_ClearedMember_GetsFilteredPageWithExactLimited()
    {
        (RoomId room, List<MemberId> members) = await this.SeedRoomAsync(RoomKind.PublicChannel, 2, 60).ConfigureAwait(true);
        _ = await _chat.ClearRoomHistoryAsync(_organization, room, members[1], 58).ConfigureAwait(true);

        SyncRoomResult cleared = await _service.SyncRoomAsync(this.Context(members[1]), room, 0, 10).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, cleared.Status);
        Assert.False(cleared.HasMore);
        Assert.Equal([59L, 60L], [.. cleared.Messages.Select(static m => m.RoomSeq)]);

        SyncRoomResult full = await _service.SyncRoomAsync(this.Context(members[0]), room, 0, 10).ConfigureAwait(true);
        Assert.True(full.HasMore);
        Assert.Equal(Enumerable.Range(51, 10).Select(static i => (long)i), [.. full.Messages.Select(static m => m.RoomSeq)]);
    }

    [Fact]
    public async Task GetRoomHistory_ClearedMember_HasMoreIsExact()
    {
        (RoomId room, List<MemberId> members) = await this.SeedRoomAsync(RoomKind.PublicChannel, 2, 60).ConfigureAwait(true);
        _ = await _chat.ClearRoomHistoryAsync(_organization, room, members[1], 55).ConfigureAwait(true);

        GetRoomHistoryResult three = await _service.GetRoomHistoryAsync(this.Context(members[1]), room, 0, 3).ConfigureAwait(true);
        Assert.True(three.HasMore);
        Assert.Equal([58L, 59L, 60L], [.. three.Messages.Select(static m => m.RoomSeq)]);

        GetRoomHistoryResult five = await _service.GetRoomHistoryAsync(this.Context(members[1]), room, 0, 5).ConfigureAwait(true);
        Assert.False(five.HasMore);
        Assert.Equal([56L, 57L, 58L, 59L, 60L], [.. five.Messages.Select(static m => m.RoomSeq)]);
    }

    [Fact]
    public async Task GetRoomHistoryAround_AMessage500RowsBack_HoldsItBelowABoundAboveIt()
    {
        (RoomId room, List<MemberId> members) = await this.SeedRoomAsync(RoomKind.PublicChannel, 2, 560).ConfigureAwait(true);
        MessageRecord target = await this.AtAsync(room, members[0], 60).ConfigureAwait(true);

        GetRoomHistoryResult around = await _service.GetRoomHistoryAroundAsync(this.Context(members[1]), room, target.Id, 40).ConfigureAwait(true);

        Assert.Equal((OpStatus.Ok, 80L, true), (around.Status, around.BeforeRoomSeq, around.HasMore));
        Assert.Equal(Enumerable.Range(40, 40).Select(static i => (long)i), [.. around.Messages.Select(static m => m.RoomSeq)]);
        GetRoomHistoryResult one = await _service.GetRoomHistoryAroundAsync(this.Context(members[1]), room, target.Id, 1).ConfigureAwait(true);
        Assert.Equal([60L], [.. one.Messages.Select(static m => m.RoomSeq)]);
    }

    [Fact]
    public async Task GetRoomHistoryAround_AMessageTheMemberCannotRead_AnswersOkWithNothing()
    {
        (RoomId room, List<MemberId> members) = await this.SeedRoomAsync(RoomKind.PublicChannel, 2, 4).ConfigureAwait(true);
        (RoomId elsewhere, List<MemberId> others) = await this.SeedRoomAsync(RoomKind.PublicChannel, 2, 1).ConfigureAwait(true);
        MessageRecord cleared = await this.AtAsync(room, members[0], 2).ConfigureAwait(true);
        MessageRecord hidden = await this.AtAsync(room, members[0], 3).ConfigureAwait(true);
        MessageRecord expired = await this.AppendAsync(room, members[0], "short", expiresAt: _time.GetUtcNow().AddMinutes(1)).ConfigureAwait(true);
        MessageRecord foreign = await this.AtAsync(elsewhere, others[0], 1).ConfigureAwait(true);
        _ = await _chat.ClearRoomHistoryAsync(_organization, room, members[1], 2).ConfigureAwait(true);
        _ = await _chat.HideMessageForMemberAsync(_organization, room, members[1], hidden.Id, _time.GetUtcNow()).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromMinutes(2));

        foreach (MessageId id in new[] { MessageId.NewVersion7(), foreign.Id, cleared.Id, hidden.Id, expired.Id })
        {
            GetRoomHistoryResult nothing = await _service.GetRoomHistoryAroundAsync(this.Context(members[1]), room, id, 50).ConfigureAwait(true);
            Assert.Equal((OpStatus.Ok, 0L, false), (nothing.Status, nothing.BeforeRoomSeq, nothing.HasMore));
            Assert.Empty(nothing.Messages);
        }
    }

    [Fact]
    public async Task GetRoomHistoryAround_ARecalledMessage_ComesWithoutABody_AndANonMemberIsRefusedAsBefore()
    {
        (RoomId room, List<MemberId> members) = await this.SeedRoomAsync(RoomKind.PrivateChannel, 2, 2).ConfigureAwait(true);
        MessageRecord target = await this.AtAsync(room, members[0], 1).ConfigureAwait(true);
        _ = await _chat.RecallMessageAsync(
            _organization, room, target.Id, members[0], canRecallOwn: true, canRemoveOthers: false, TimeSpan.FromHours(1), _time.GetUtcNow()).ConfigureAwait(true);
        MemberId stranger = MemberId.NewVersion7();
        this.SeedMember(stranger, "Stranger");

        GetRoomHistoryResult around = await _service.GetRoomHistoryAroundAsync(this.Context(members[1]), room, target.Id, 50).ConfigureAwait(true);
        GetRoomHistoryResult refused = await _service.GetRoomHistoryAroundAsync(this.Context(stranger), room, target.Id, 50).ConfigureAwait(true);

        Assert.True(string.IsNullOrEmpty(Assert.Single(around.Messages, m => m.Id == target.Id).Body));
        Assert.Equal(OpStatus.NotFound, refused.Status);
        Assert.Empty(refused.Messages);
    }

    [Fact]
    public async Task SyncRoom_StoreReturnsHiddenRows_ServiceBackstopStillDropsThem()
    {
        (RoomId room, List<MemberId> members) = await this.SeedRoomAsync(RoomKind.PublicChannel, 2, 5).ConfigureAwait(true);
        _ = await _chat.ClearRoomHistoryAsync(_organization, room, members[1], 2).ConfigureAwait(true);
        DateTimeOffset now = _time.GetUtcNow();
        MessageRecord template = (await _chat.SyncRoomDeltaAsync(_organization, room, members[0], 0, 50).ConfigureAwait(true)).Messages[0];
        MessageRecord expired = template with { Id = MessageId.NewVersion7(), RoomSeq = 4, ModSeq = 4, ExpiresAt = now.AddMinutes(-1) };
        MessageRecord cleared = template with { Id = MessageId.NewVersion7(), RoomSeq = 1, ModSeq = 1 };
        MessageRecord visible = template with { Id = MessageId.NewVersion7(), RoomSeq = 5, ModSeq = 5, ExpiresAt = null };
        HostileTimelineStore hostile = new(_chat, [cleared, expired, visible]);
        RoomSyncService sync = new(_chat, hostile, _identity, _realtime, _time, _chat);

        SyncRoomResult delta = await sync.SyncRoomAsync(this.Context(members[1]), room, 0, 50).ConfigureAwait(true);
        GetRoomHistoryResult history = await sync.GetRoomHistoryAsync(this.Context(members[1]), room, 0, 50).ConfigureAwait(true);

        Assert.Equal([5L], [.. delta.Messages.Select(static m => m.RoomSeq)]);
        Assert.Equal([5L], [.. history.Messages.Select(static m => m.RoomSeq)]);
    }

    [Fact]
    public async Task SyncRoom_NonMemberWithOverseePermission_IsStillDenied()
    {
        (RoomId privateRoom, List<MemberId> privateMembers) = await this.SeedRoomAsync(RoomKind.PrivateChannel, 2, 3).ConfigureAwait(true);
        (RoomId publicRoom, List<MemberId> _) = await this.SeedRoomAsync(RoomKind.PublicChannel, 2, 3).ConfigureAwait(true);
        MemberId auditor = MemberId.NewVersion7();
        this.SeedMember(auditor, "Auditor");
        RequestContext context = this.Context(auditor, SystemRoleCatalog.AuditorSlug);

        Assert.Equal(OpStatus.NotFound, (await _service.SyncRoomAsync(context, privateRoom, 0, 10).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await _service.GetRoomHistoryAsync(context, privateRoom, 0, 10).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await _service.SearchRoomMessagesAsync(context, privateRoom, "m", null, null, null, 10).ConfigureAwait(true)).Status);

        Assert.Equal(OpStatus.Forbidden, (await _service.SyncRoomAsync(context, publicRoom, 0, 10).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await _service.GetRoomHistoryAsync(context, publicRoom, 0, 10).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await _service.SearchRoomMessagesAsync(context, publicRoom, "m", null, null, null, 10).ConfigureAwait(true)).Status);

        Assert.NotEmpty(privateMembers);
    }

    private async Task<(RoomId Room, List<MemberId> Members)> SeedRoomAsync(RoomKind kind, int memberCount, int messages)
    {
        DateTimeOffset now = _time.GetUtcNow();
        RoomId room = RoomId.NewVersion7();
        List<MemberId> members = [];
        List<RoomMemberRecord> records = [];
        for (int i = 0; i < memberCount; i++)
        {
            MemberId id = MemberId.NewVersion7();
            members.Add(id);
            this.SeedMember(id, $"Member {i}");
            records.Add(new RoomMemberRecord
            {
                OrganizationId = _organization,
                RoomId = room,
                MemberId = id,
                Role = i == 0 ? RoomMemberRole.Owner : RoomMemberRole.Member,
                JoinedAt = now,
            });
        }

        _chat.SeedRoom(
            new RoomRecord
            {
                OrganizationId = _organization,
                Id = room,
                Kind = kind,
                Name = "room",
                CreatedBy = members[0],
                CreatedAt = now,
                MemberCount = memberCount,
            },
            [.. records]);

        for (int i = 1; i <= messages; i++)
        {
            _ = await this.AppendAsync(room, members[0], $"m{i}").ConfigureAwait(true);
        }

        return (room, members);
    }

    private async Task<MessageRecord> AtAsync(RoomId room, MemberId reader, long seq)
    {
        (bool _, IReadOnlyList<MessageRecord> page) = await _chat.GetRoomHistoryBeforeAsync(_organization, room, reader, seq + 1, 1).ConfigureAwait(true);
        return Assert.Single(page);
    }

    private async Task<MessageRecord> AppendAsync(
        RoomId room,
        MemberId sender,
        string body,
        bool mentionAll = false,
        IReadOnlyList<MemberId>? mentions = null,
        DateTimeOffset? expiresAt = null)
    {
        ChatStoreAppendResult result = await _chat.AppendMessageAsync(
            _organization,
            new ChatStoreAppendRequest
            {
                RoomId = room,
                CandidateMessageId = MessageId.NewVersion7(),
                SenderId = sender,
                ClientMessageId = Guid.CreateVersion7(),
                Kind = MessageKind.User,
                Body = body,
                MentionAll = mentionAll,
                MentionIds = mentions ?? [],
                NowUtc = _time.GetUtcNow(),
                ExpiresAtUtc = expiresAt,
            }).ConfigureAwait(true);
        Assert.Equal(ChatStoreAppendStatus.Appended, result.Status);
        return result.Message!;
    }

    private void SeedMember(MemberId memberId, string displayName)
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

    private RequestContext Context(MemberId memberId, string roleSlug = SystemRoleCatalog.MemberSlug)
    {
        IReadOnlyList<OrganizationRoleDefinition> systemRoles = SystemRoleCatalog.CreateSystemRoles(_organization, _time.GetUtcNow());
        OrganizationRoleDefinition[] assigned = [.. systemRoles.Where(r => string.Equals(r.Slug, roleSlug, StringComparison.Ordinal))];
        return new RequestContext(
            _organization,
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

    /// <summary>Timeline store that ignores visibility and returns a hand-built page, to prove the service backstop.</summary>
    private sealed class HostileTimelineStore : IRoomTimelineStore
    {
        private readonly InMemoryChatStore _inner;
        private readonly IReadOnlyList<MessageRecord> _page;

        public HostileTimelineStore(InMemoryChatStore inner, IReadOnlyList<MessageRecord> page)
        {
            _inner = inner;
            _page = page;
        }

        public Task<ChatStoreAppendResult> AppendMessageAsync(OrganizationId organizationId, ChatStoreAppendRequest request, CancellationToken ct = default)
            => _inner.AppendMessageAsync(organizationId, request, ct);

        public Task<(long LastReadSeq, int MentionCount)?> MarkRoomReadAsync(OrganizationId organizationId, RoomId roomId, MemberId memberId, long upToRoomSeq, CancellationToken ct = default)
            => _inner.MarkRoomReadAsync(organizationId, roomId, memberId, upToRoomSeq, ct);

        public Task<IReadOnlyList<RoomSummaryRecord>> SyncRoomsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
            => _inner.SyncRoomsAsync(organizationId, memberId, ct);

        public Task<RoomDelta> SyncRoomDeltaAsync(
            OrganizationId organizationId, RoomId roomId, MemberId memberId, long sinceModSeq, int limit, long lowestHeldSeq = 0, CancellationToken ct = default)
            => Task.FromResult(new RoomDelta(false, _page, 0, []));

        public Task<(bool HasMore, IReadOnlyList<MessageRecord> Messages)> GetRoomHistoryBeforeAsync(
            OrganizationId organizationId, RoomId roomId, MemberId memberId, long beforeRoomSeq, int limit, CancellationToken ct = default)
            => Task.FromResult((false, _page));

        public Task<(long BeforeRoomSeq, bool HasMore, IReadOnlyList<MessageRecord> Messages)> GetRoomHistoryAroundAsync(
            OrganizationId organizationId, RoomId roomId, MemberId memberId, MessageId messageId, int lead, int limit, CancellationToken ct = default)
            => Task.FromResult((1000L, false, _page));
    }

    private sealed class NullPublisher : IRealtimePublisher
    {
        public Task PublishRoomMembersChangedAsync(OrganizationId organizationId, RoomId roomId, ulong? excludeConnectionKey = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishPollChangedAsync(OrganizationId organizationId, RoomId roomId, MessageId messageId, PollRecord poll, MessageHiddenMembers hiddenFrom, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishOwnPollVoteAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, MessageId messageId, PollRecord poll, ulong excludeConnectionKey, CancellationToken ct = default)
            => Task.CompletedTask;

        public IRoomGroupWatch WatchMemberRooms(OrganizationId organizationId, MemberId memberId) => NoRoomGroupWatch.Instance;

        public Task JoinAuthenticatedGroupsAsync(ulong connectionKey, OrganizationId organizationId, MemberId memberId, CancellationToken ct = default) => Task.CompletedTask;

        public Task JoinRoomGroupsAsync(ulong connectionKey, OrganizationId organizationId, IReadOnlyList<RoomId> roomIds, CancellationToken ct = default) => Task.CompletedTask;

        public Task AddMemberToRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, CancellationToken ct = default) => Task.CompletedTask;

        public Task RemoveMemberFromRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishRoomMessageChangedAsync(OrganizationId organizationId, MessageRecord message, MessageHiddenMembers hiddenFrom, RoomTimelineEventKind kind, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishRoomMessageCreatedAsync(OrganizationId organizationId, MessageRecord message, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishRoomListChangedAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, RoomListChangeKind changeKind, long lastReadSeq = 0, int mentionCount = 0, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishConversationLabelsChangedAsync(OrganizationId organizationId, MemberId memberId, IReadOnlyList<ConversationLabelRecord> labels, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishContactsChangedAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default) => Task.CompletedTask;

        public Task DisconnectDeviceSessionAsync(OrganizationId organizationId, MemberId memberId, DeviceSessionId sessionId, SessionRevokeReason reason, CancellationToken ct = default) => Task.CompletedTask;

        public Task DisconnectMemberAsync(OrganizationId organizationId, MemberId memberId, SessionRevokeReason reason, CancellationToken ct = default) => Task.CompletedTask;

        public Task NotifyMemberPermissionsChangedAsync(OrganizationId organizationId, MemberId memberId, EffectivePermissionSet permissions, int permissionEpoch, CancellationToken ct = default) => Task.CompletedTask;
    }
}
