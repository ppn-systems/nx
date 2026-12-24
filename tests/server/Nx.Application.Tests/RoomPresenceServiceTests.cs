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

/// <summary>Typing fan-out gates, read-state queries and read-receipt publication, with in-memory stores and a recording notifier.</summary>
public sealed class RoomPresenceServiceTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryChatStore _chat;
    private readonly RecordingPresenceNotifier _presence = new();
    private readonly ChatTestServices _service;
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private bool _organizationSeeded;

    public RoomPresenceServiceTests()
    {
        _chat = new InMemoryChatStore(_time, _identity);
        _service = ChatRoomServiceComposer.Create(_chat, _identity, new NullRealtime(), _time, null, _presence);
    }

    [Fact]
    public async Task SetTyping_MemberOfSmallRoom_PublishesToRoomExcludingSourceConnection()
    {
        (RoomId room, List<MemberId> members) = await this.SeedRoomAsync(RoomKind.PublicChannel, 50).ConfigureAwait(true);

        OpStatus status = await _service.SetTypingAsync(this.Context(members[0], 77UL), room, true, 77UL).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Typing typing = Assert.Single(_presence.Typings);
        Assert.Equal((_organization, room, members[0], true, 77UL), (typing.Organization, typing.Room, typing.Member, typing.IsTyping, typing.Exclude));
    }

    [Fact]
    public async Task SetTyping_RoomLargerThanFifty_IsOkNoopAndPublishesNothing()
    {
        (RoomId room, List<MemberId> members) = await this.SeedRoomAsync(RoomKind.PublicChannel, 51).ConfigureAwait(true);

        OpStatus status = await _service.SetTypingAsync(this.Context(members[0]), room, true, null).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Empty(_presence.Typings);
    }

    [Fact]
    public async Task SetTyping_NonMember_ReturnsNotFoundForPrivateRoomAndPublishesNothing()
    {
        (RoomId room, List<MemberId> _) = await this.SeedRoomAsync(RoomKind.PrivateChannel, 3).ConfigureAwait(true);
        MemberId outsider = this.SeedMember("Outsider");

        OpStatus status = await _service.SetTypingAsync(this.Context(outsider), room, true, null).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, status);
        Assert.Empty(_presence.Typings);
    }

    [Fact]
    public async Task SetTyping_OrganizationReceiptsDisabled_IsOkNoopAndPublishesNothing()
    {
        (RoomId room, List<MemberId> members) = await this.SeedRoomAsync(RoomKind.PublicChannel, 3).ConfigureAwait(true);
        await this.SetReceiptsEnabledAsync(false).ConfigureAwait(true);

        OpStatus status = await _service.SetTypingAsync(this.Context(members[0]), room, true, null).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Empty(_presence.Typings);
    }

    [Fact]
    public async Task SetTyping_EmptyRoomId_ReturnsInvalid()
    {
        (RoomId _, List<MemberId> members) = await this.SeedRoomAsync(RoomKind.PublicChannel, 2).ConfigureAwait(true);

        OpStatus status = await _service.SetTypingAsync(this.Context(members[0]), default, true, null).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, status);
    }

    [Fact]
    public async Task GetRoomReadStates_DirectRoom_ReturnsOtherMemberPositionWithId()
    {
        (RoomId room, List<MemberId> members) = await this.SeedRoomAsync(RoomKind.Direct, 2, [0, 7]).ConfigureAwait(true);

        (OpStatus status, RoomReadStates states) = await _service.GetRoomReadStatesAsync(this.Context(members[0]), room).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.True(states.ReceiptsEnabled);
        Assert.False(states.IsAggregate);
        Assert.Equal([members[1]], states.MemberIds);
        Assert.Equal([7L], states.ReadSeqs);
    }

    [Fact]
    public async Task GetRoomReadStates_RoomOfTwentyOne_IsAggregateWithNoMemberIds()
    {
        (RoomId room, List<MemberId> members) = await this.SeedRoomAsync(RoomKind.PublicChannel, 21, [.. Enumerable.Range(0, 21).Select(static i => (long)i)]).ConfigureAwait(true);

        (OpStatus status, RoomReadStates states) = await _service.GetRoomReadStatesAsync(this.Context(members[0]), room).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.True(states.IsAggregate);
        Assert.Empty(states.MemberIds);
        Assert.Equal(20, states.ReadSeqs.Count);
    }

    [Fact]
    public async Task GetRoomReadStates_RoomOfTwenty_IsNotAggregate()
    {
        (RoomId room, List<MemberId> members) = await this.SeedRoomAsync(RoomKind.PublicChannel, 20).ConfigureAwait(true);

        (OpStatus _, RoomReadStates states) = await _service.GetRoomReadStatesAsync(this.Context(members[0]), room).ConfigureAwait(true);

        Assert.False(states.IsAggregate);
        Assert.Equal(19, states.MemberIds.Count);
        Assert.Equal(states.MemberIds.Count, states.ReadSeqs.Count);
    }

    [Fact]
    public async Task GetRoomReadStates_ExcludesCaller()
    {
        (RoomId room, List<MemberId> members) = await this.SeedRoomAsync(RoomKind.PublicChannel, 4).ConfigureAwait(true);

        (OpStatus _, RoomReadStates states) = await _service.GetRoomReadStatesAsync(this.Context(members[2]), room).ConfigureAwait(true);

        Assert.DoesNotContain(members[2], states.MemberIds);
        Assert.Equal(3, states.MemberIds.Count);
    }

    [Fact]
    public async Task GetRoomReadStates_OrganizationReceiptsDisabled_ReturnsEnabledFalseAndEmptyArrays()
    {
        (RoomId room, List<MemberId> members) = await this.SeedRoomAsync(RoomKind.PublicChannel, 4).ConfigureAwait(true);
        await this.SetReceiptsEnabledAsync(false).ConfigureAwait(true);

        (OpStatus status, RoomReadStates states) = await _service.GetRoomReadStatesAsync(this.Context(members[0]), room).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.False(states.ReceiptsEnabled);
        Assert.Empty(states.MemberIds);
        Assert.Empty(states.ReadSeqs);
    }

    [Fact]
    public async Task GetRoomReadStates_NonMember_ReturnsNonMemberStatus()
    {
        (RoomId room, List<MemberId> _) = await this.SeedRoomAsync(RoomKind.PrivateChannel, 3).ConfigureAwait(true);
        MemberId outsider = this.SeedMember("Outsider");

        (OpStatus status, RoomReadStates states) = await _service.GetRoomReadStatesAsync(this.Context(outsider), room).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, status);
        Assert.Empty(states.ReadSeqs ?? []);
    }

    [Fact]
    public async Task MarkRoomRead_Advances_PublishesReadReceiptOnce()
    {
        (RoomId room, List<MemberId> members) = await this.SeedRoomAsync(RoomKind.PublicChannel, 20, messages: 3).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await _service.MarkRoomReadAsync(this.Context(members[1]), room, 3).ConfigureAwait(true));

        Receipt receipt = Assert.Single(_presence.Receipts);
        Assert.Equal((_organization, room, members[1], 3L), (receipt.Organization, receipt.Room, receipt.Member, receipt.LastReadSeq));
    }

    [Fact]
    public async Task MarkRoomRead_NoAdvance_PublishesNoReceipt()
    {
        (RoomId room, List<MemberId> members) = await this.SeedRoomAsync(RoomKind.PublicChannel, 5, messages: 3).ConfigureAwait(true);

        _ = await _service.MarkRoomReadAsync(this.Context(members[1]), room, 3).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await _service.MarkRoomReadAsync(this.Context(members[1]), room, 3).ConfigureAwait(true));

        _ = Assert.Single(_presence.Receipts);
    }

    [Fact]
    public async Task MarkRoomRead_LargeRoom_PublishesNoReceipt()
    {
        (RoomId room, List<MemberId> members) = await this.SeedRoomAsync(RoomKind.PublicChannel, 21, messages: 3).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await _service.MarkRoomReadAsync(this.Context(members[1]), room, 3).ConfigureAwait(true));

        Assert.Empty(_presence.Receipts);
    }

    [Fact]
    public async Task MarkRoomRead_OrganizationReceiptsDisabled_StillAdvancesCursorButPublishesNoReceipt()
    {
        (RoomId room, List<MemberId> members) = await this.SeedRoomAsync(RoomKind.PublicChannel, 5, messages: 3).ConfigureAwait(true);
        await this.SetReceiptsEnabledAsync(false).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await _service.MarkRoomReadAsync(this.Context(members[1]), room, 3).ConfigureAwait(true));

        Assert.Empty(_presence.Receipts);
        RoomMemberRecord? stored = await _chat.GetRoomMemberAsync(_organization, room, members[1]).ConfigureAwait(true);
        Assert.Equal(3L, stored!.LastReadSeq);
    }

    private async Task<(RoomId Room, List<MemberId> Members)> SeedRoomAsync(
        RoomKind kind,
        int memberCount,
        long[]? readSeqs = null,
        int messages = 0)
    {
        DateTimeOffset now = _time.GetUtcNow();
        RoomId room = RoomId.NewVersion7();
        List<MemberId> members = [];
        List<RoomMemberRecord> records = [];
        for (int i = 0; i < memberCount; i++)
        {
            MemberId id = this.SeedMember($"Member {i}");
            members.Add(id);
            records.Add(new RoomMemberRecord
            {
                OrganizationId = _organization,
                RoomId = room,
                MemberId = id,
                Role = i == 0 ? RoomMemberRole.Owner : RoomMemberRole.Member,
                JoinedAt = now,
                LastReadSeq = readSeqs is null ? 0 : readSeqs[i],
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
            ChatStoreAppendResult result = await _chat.AppendMessageAsync(
                _organization,
                new ChatStoreAppendRequest
                {
                    RoomId = room,
                    CandidateMessageId = MessageId.NewVersion7(),
                    SenderId = members[0],
                    ClientMessageId = Guid.CreateVersion7(),
                    Kind = MessageKind.User,
                    Body = $"m{i}",
                    MentionIds = [],
                    NowUtc = now,
                }).ConfigureAwait(true);
            Assert.Equal(ChatStoreAppendStatus.Appended, result.Status);
        }

        return (room, members);
    }

    private MemberId SeedMember(string displayName)
    {
        MemberId memberId = MemberId.NewVersion7();
        DateTimeOffset now = _time.GetUtcNow();
        if (!_organizationSeeded)
        {
            this.UpsertOrganization(true);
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
        return memberId;
    }

    private Task SetReceiptsEnabledAsync(bool enabled)
    {
        this.UpsertOrganization(enabled);
        return Task.CompletedTask;
    }

    private void UpsertOrganization(bool receiptsEnabled)
        => _identity.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = _organization,
            Slug = $"slug-{_organization.Value:N}",
            Name = "Test Organization",
            Status = OrganizationStatus.Active,
            CreatedAt = _time.GetUtcNow(),
            ChatReceiptsEnabled = receiptsEnabled,
        }).GetAwaiter().GetResult();

    private RequestContext Context(MemberId memberId, ulong connectionKey = 1UL)
    {
        IReadOnlyList<OrganizationRoleDefinition> systemRoles = SystemRoleCatalog.CreateSystemRoles(_organization, _time.GetUtcNow());
        OrganizationRoleDefinition[] assigned = [.. systemRoles.Where(r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal))];
        return new RequestContext(
            _organization,
            memberId,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Member,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions(assigned),
            1,
            connectionKey,
            CancellationToken.None);
    }

    private sealed record Typing(OrganizationId Organization, RoomId Room, MemberId Member, bool IsTyping, ulong? Exclude);

    private sealed record Receipt(OrganizationId Organization, RoomId Room, MemberId Member, long LastReadSeq);

    private sealed class RecordingPresenceNotifier : IRoomPresenceNotifier
    {
        public List<Typing> Typings { get; } = [];

        public List<Receipt> Receipts { get; } = [];

        public Task PublishTypingAsync(OrganizationId organizationId, RoomId roomId, MemberId memberId, bool isTyping, ulong? excludeConnectionKey = null, CancellationToken ct = default)
        {
            this.Typings.Add(new Typing(organizationId, roomId, memberId, isTyping, excludeConnectionKey));
            return Task.CompletedTask;
        }

        public Task PublishReadReceiptAsync(OrganizationId organizationId, RoomId roomId, MemberId memberId, long lastReadSeq, CancellationToken ct = default)
        {
            this.Receipts.Add(new Receipt(organizationId, roomId, memberId, lastReadSeq));
            return Task.CompletedTask;
        }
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
