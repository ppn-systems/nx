// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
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
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Chat.Messages.Reading;

/// <summary>Pins that <c>MarkRoomRead</c> reads the room and the caller's prior membership in one lookup per call and publishes a read receipt only when the sequence advances.</summary>
public sealed class RoomMarkReadPriorLookupTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryChatStore _chat;
    private readonly CountingRoomAccessStore _access;
    private readonly RecordingPresence _presence = new();
    private readonly RecordingRealtime _realtime = new();
    private readonly RoomMessagingService _service;
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private bool _organizationSeeded;

    public RoomMarkReadPriorLookupTests()
    {
        _chat = new InMemoryChatStore(_time, _identity);
        _access = new CountingRoomAccessStore(_chat);
        _service = new RoomMessagingService(
            _access,
            _chat,
            _realtime,
            _time,
            NullLogger.Instance,
            new InMemoryStorageObjectStore(),
            new InMemorySendPrecheckStore(_chat, _chat, _identity),
            _presence);
    }

    [Fact]
    public async Task MarkRoomRead_LargeRoom_PerformsOneRoomLookup_AndPublishesNoReceipt()
    {
        (RoomId room, List<MemberId> members) = await this.SeedRoomAsync(RoomKind.PublicChannel, ChatReceiptPolicy.SmallRoomMaxMembers + 1, 3).ConfigureAwait(true);

        OpStatus status = await _service.MarkRoomReadAsync(this.Context(members[1]), room, 3).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(1, _access.Calls);
        Assert.Equal((RoomListChangeKind.ReadStateUpdated, 3L), Assert.Single(_realtime.ListChanges));
        Assert.Empty(_presence.Receipts);
    }

    [Fact]
    public async Task MarkRoomRead_SmallRoom_PerformsOneLookupPerCall_AndPublishesReceiptOnlyWhenSeqAdvances()
    {
        (RoomId room, List<MemberId> members) = await this.SeedRoomAsync(RoomKind.PublicChannel, 5, 3).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await _service.MarkRoomReadAsync(this.Context(members[1]), room, 3).ConfigureAwait(true));
        Assert.Equal(1, _access.Calls);
        Assert.Equal(3L, Assert.Single(_presence.Receipts).LastReadSeq);

        Assert.Equal(OpStatus.Ok, await _service.MarkRoomReadAsync(this.Context(members[1]), room, 3).ConfigureAwait(true));
        Assert.Equal(2, _access.Calls);
        _ = Assert.Single(_presence.Receipts);
    }

    [Fact]
    public async Task MarkRoomRead_NonMember_ReturnsResolvedStatus_WithoutWritingOrPublishing()
    {
        (RoomId room, List<MemberId> _) = await this.SeedRoomAsync(RoomKind.PrivateChannel, ChatReceiptPolicy.SmallRoomMaxMembers + 1, 0).ConfigureAwait(true);
        MemberId outsider = this.SeedMember("Outsider");
        IRoomTimelineStore timeline = Substitute.For<IRoomTimelineStore>();
        RoomMessagingService service = new(
            _access,
            timeline,
            _realtime,
            _time,
            NullLogger.Instance,
            new InMemoryStorageObjectStore(),
            new InMemorySendPrecheckStore(_chat, _chat, _identity),
            _presence);

        OpStatus status = await service.MarkRoomReadAsync(this.Context(outsider), room, 1).ConfigureAwait(true);

        Assert.Equal(ChatDomainPolicy.ResolveNonMemberStatus(RoomKind.PrivateChannel), status);
        Assert.Empty(_realtime.ListChanges);
        Assert.Empty(_presence.Receipts);
        _ = timeline.DidNotReceiveWithAnyArgs().MarkRoomReadAsync(default, default, default, default, default);
    }

    private async Task<(RoomId Room, List<MemberId> Members)> SeedRoomAsync(RoomKind kind, int memberCount, int messages)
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

    private sealed record Receipt(OrganizationId Organization, RoomId Room, MemberId Member, long LastReadSeq);

    private sealed class RecordingPresence : IRoomPresenceNotifier
    {
        public List<Receipt> Receipts { get; } = [];

        public Task PublishTypingAsync(OrganizationId organizationId, RoomId roomId, MemberId memberId, bool isTyping, ulong? excludeConnectionKey = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishReadReceiptAsync(OrganizationId organizationId, RoomId roomId, MemberId memberId, long lastReadSeq, CancellationToken ct = default)
        {
            this.Receipts.Add(new Receipt(organizationId, roomId, memberId, lastReadSeq));
            return Task.CompletedTask;
        }
    }

    private sealed class CountingRoomAccessStore : IRoomAccessStore
    {
        private readonly IRoomAccessStore _inner;

        public CountingRoomAccessStore(IRoomAccessStore inner) => _inner = inner;

        public int Calls { get; private set; }

        public Task<bool> IsFileClearedForMemberAsync(OrganizationId organizationId, RoomId roomId, MemberId memberId, StorageObjectId objectId, CancellationToken ct = default)
            => _inner.IsFileClearedForMemberAsync(organizationId, roomId, memberId, objectId, ct);

        public Task<RoomActorRead> GetRoomActorAsync(OrganizationId organizationId, RoomId roomId, MemberId memberId, CancellationToken ct = default)
        {
            this.Calls++;
            return _inner.GetRoomActorAsync(organizationId, roomId, memberId, ct);
        }

        public Task<RoomWithMembership?> GetRoomWithMembershipAsync(OrganizationId organizationId, RoomId roomId, MemberId memberId, CancellationToken ct = default)
        {
            this.Calls++;
            return _inner.GetRoomWithMembershipAsync(organizationId, roomId, memberId, ct);
        }
    }

    private sealed class RecordingRealtime : IRealtimePublisher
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

        public List<(RoomListChangeKind Kind, long LastReadSeq)> ListChanges { get; } = [];

        public Task PublishRoomListChangedAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, RoomListChangeKind changeKind, long lastReadSeq = 0, int mentionCount = 0, CancellationToken ct = default)
        {
            this.ListChanges.Add((changeKind, lastReadSeq));
            return Task.CompletedTask;
        }

        public Task PublishConversationLabelsChangedAsync(OrganizationId organizationId, MemberId memberId, IReadOnlyList<ConversationLabelRecord> labels, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishContactsChangedAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default) => Task.CompletedTask;

        public Task DisconnectDeviceSessionAsync(OrganizationId organizationId, MemberId memberId, DeviceSessionId sessionId, SessionRevokeReason reason, CancellationToken ct = default) => Task.CompletedTask;

        public Task DisconnectMemberAsync(OrganizationId organizationId, MemberId memberId, SessionRevokeReason reason, CancellationToken ct = default) => Task.CompletedTask;

        public Task NotifyMemberPermissionsChangedAsync(OrganizationId organizationId, MemberId memberId, EffectivePermissionSet permissions, int permissionEpoch, CancellationToken ct = default) => Task.CompletedTask;
    }
}
