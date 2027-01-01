// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Chat.Board;
using Nx.Abstractions.Chat.Contacts;
using Nx.Abstractions.Chat.Messages;
using Nx.Abstractions.Context;
using Nx.Abstractions.Realtime;
using Nx.Abstractions.Storage;
using Nx.Application.Chat.Board;
using Nx.Application.Chat.Rooms;
using Nx.Application.Storage;
using Nx.Application.Tests.Fixtures;
using Nx.Contracts.Chat.Board;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Storage;
using Nx.Domain.Chat.Board;
using Nx.Domain.Chat.Contacts;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Storage;
using Nx.Infrastructure.Storage;
using Nx.Server.TestDoubles.Chat;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Chat.Rooms;

/// <summary>
/// A deleted room does not exist for anyone but the audited oversee mode: every operation that takes a room id answers
/// <see cref="OpStatus.NotFound"/> to its former members, and the lists that go by membership leave it out.
/// </summary>
public sealed class DeletedRoomAccessTests
{
    private const string Word = "quarterly";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 24, 9, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryStorageObjectStore _objects = new();
    private readonly InMemoryChatStore _chat;
    private readonly ChatTestServices _services;
    private readonly RoomAdministrationService _administration;
    private readonly StorageService _storage;
    private readonly RoomPollService _polls;
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly MemberId _owner;
    private readonly MemberId _member;
    private readonly MemberId _newcomer;

    public DeletedRoomAccessTests()
    {
        _chat = new InMemoryChatStore(_time, _identity);
        _identity.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = _organization,
            Slug = $"slug-{_organization.Value:N}",
            Name = "Test Organization",
            Status = OrganizationStatus.Active,
            ChatReceiptsEnabled = true,
            CreatedAt = _time.GetUtcNow(),
        }).GetAwaiter().GetResult();
        _identity.EnsureSystemRolesSeededAsync(_organization, SystemRoleCatalog.CreateSystemRoles(_organization, _time.GetUtcNow())).GetAwaiter().GetResult();
        _owner = this.SeedMember("Owner");
        _member = this.SeedMember("Member");
        _newcomer = this.SeedMember("Newcomer");

        NoopRealtime realtime = new();
        _services = ChatRoomServiceComposer.Create(_chat, _identity, realtime, _time, _objects);
        _administration = new RoomAdministrationService(_chat, _chat, _identity, realtime, realtime, _time);
        _polls = new RoomPollService(_services, _chat, _chat, realtime, realtime, _time, NullLogger.Instance);
        _storage = new StorageService(
            _objects,
            _chat,
            _chat,
            _identity,
            new HmacKeccakStorageTicketSigner("deleted-room-test-storage-secret-2026"),
            _time,
            "http://127.0.0.1:8080",
            TestDependencies.MediaAccess(),
            null,
            TestDependencies.Quota());
    }

    private sealed record Seeded(RoomId Room, MessageId Message, BoardItemId Item, StorageObjectId Attachment, MessageId Poll);

    // One entry per operation that takes a room id, keyed "Interface.Method". Each gets a room of its own.
    private Dictionary<string, Func<Seeded, Task<OpStatus>>> Operations()
    {
        RequestContext owner = this.Context(_owner);
        return new(StringComparer.Ordinal)
        {
            ["IContactRelationshipService.SendRoomInvitationAsync"] = s => _services.SendRoomInvitationAsync(owner, s.Room, _newcomer),
            ["IRoomInvitationService.SendRoomInvitationAsync"] = s => _services.SendRoomInvitationAsync(owner, s.Room, _newcomer),
            ["IConversationLabelService.SetRoomLabelsAsync"] = s => _services.SetRoomLabelsAsync(owner, s.Room, []),
            ["IRoomAdministrationService.ListMembersAsync"] = async s => (await _administration.ListMembersAsync(owner, s.Room, string.Empty, default, default, 50).ConfigureAwait(false)).Status,
            ["IRoomAdministrationService.SetRoleAsync"] = s => _administration.SetRoleAsync(owner, s.Room, _member, RoomMemberRole.Owner),
            ["IRoomAdministrationService.AddMembersAsync"] = s => _administration.AddMembersAsync(owner, s.Room, [_newcomer]),
            ["IRoomAdministrationService.RemoveMemberAsync"] = s => _administration.RemoveMemberAsync(owner, s.Room, _member),
            ["IRoomAdministrationService.SetClosedAsync"] = s => _administration.SetClosedAsync(owner, s.Room, true),
            ["IRoomBoardService.ListRoomBoardItemsAsync"] = async s => (await _services.ListRoomBoardItemsAsync(owner, s.Room).ConfigureAwait(false)).Status,
            ["IRoomBoardService.UpsertRoomBoardItemAsync"] = async s => (await _services.UpsertRoomBoardItemAsync(owner, null, s.Room, RoomBoardItemKind.Note, "t", "c", null, false).ConfigureAwait(false)).Status,
            ["IRoomBoardService.DeleteRoomBoardItemAsync"] = s => _services.DeleteRoomBoardItemAsync(owner, s.Room, s.Item),
            ["IRoomMembershipService.JoinPublicChannelAsync"] = s => _services.JoinPublicChannelAsync(owner, s.Room),
            ["IRoomMembershipService.AddRoomMembersAsync"] = s => _services.AddRoomMembersAsync(owner, s.Room, [_newcomer]),
            ["IRoomMembershipService.LeaveRoomAsync"] = s => _services.LeaveRoomAsync(owner, s.Room),
            ["IRoomMessageActionService.EditMessageAsync"] = s => _services.EditMessageAsync(owner, s.Room, s.Message, "edited"),
            ["IRoomMessageActionService.RecallMessageAsync"] = s => _services.RecallMessageAsync(owner, s.Room, s.Message),
            ["IRoomMessagingService.SendMessageAsync"] = async s => (await _services.SendMessageAsync(owner, new SendMessageCommand { RoomId = s.Room, ClientMessageId = Guid.CreateVersion7(), Body = "again" }).ConfigureAwait(false)).Status,
            ["IRoomMessagingService.MarkRoomReadAsync"] = s => _services.MarkRoomReadAsync(owner, s.Room, 1),
            ["IRoomModerationService.ListRoomMembersAsync"] = async s => (await _services.ListRoomMembersAsync(owner, s.Room).ConfigureAwait(false)).Status,
            ["IRoomModerationService.RemoveRoomMemberAsync"] = s => _services.RemoveRoomMemberAsync(owner, s.Room, _member),
            ["IRoomModerationService.SetRoomMemberRoleAsync"] = s => _services.SetRoomMemberRoleAsync(owner, s.Room, _member, RoomMemberRole.Moderator),
            ["IRoomModerationService.UpdateRoomProfileAsync"] = s => _services.UpdateRoomProfileAsync(owner, s.Room, "renamed", "topic", null),
            ["IRoomModerationService.UpdateRoomManagementAsync"] = s => _services.UpdateRoomManagementAsync(owner, s.Room, RoomMemberPermissions.None, false, false, 0),
            ["IRoomModerationService.SetRoomSharingBlockedAsync"] = s => _services.SetRoomSharingBlockedAsync(owner, s.Room, true),
            ["IRoomModerationService.DeleteRoomAsync"] = s => _services.DeleteRoomAsync(owner, s.Room),
            ["IRoomModerationService.ClearHistoryForEveryoneAsync"] = s => _services.ClearHistoryForEveryoneAsync(owner, s.Room, 1),
            ["IRoomPollService.CreatePollAsync"] = async s => (await _polls.CreatePollAsync(owner, Poll(s.Room)).ConfigureAwait(false)).Status,
            ["IRoomPollService.VoteAsync"] = async s => (await _polls.VoteAsync(owner, s.Room, s.Poll, 1).ConfigureAwait(false)).Status,
            ["IRoomPollService.ClosePollAsync"] = s => _polls.ClosePollAsync(owner, s.Room, s.Poll),
            ["IRoomPollService.GetPollsAsync"] = async s => (await _polls.GetPollsAsync(owner, s.Room, [s.Poll]).ConfigureAwait(false)).Status,
            ["IRoomPollService.ListVotersAsync"] = async s => (await _polls.ListVotersAsync(owner, s.Room, s.Poll, 0, Guid.Empty, 30).ConfigureAwait(false)).Status,
            ["IRoomPreferenceService.SetRoomPreferenceAsync"] = s => _services.SetRoomPreferenceAsync(owner, s.Room, true, 0, false),
            ["IRoomPreferenceService.SetRoomNotifyLevelAsync"] = s => _services.SetRoomNotifyLevelAsync(owner, s.Room, NotifyLevel.None),
            ["IRoomPreferenceService.ClearRoomHistoryAsync"] = s => _services.ClearRoomHistoryAsync(owner, s.Room, 1),
            ["IRoomPreferenceService.HideMessageForMeAsync"] = s => _services.HideMessageForMeAsync(owner, s.Room, s.Message),
            ["IRoomPreferenceService.SetMessagePinnedAsync"] = s => _services.SetMessagePinnedAsync(owner, s.Room, s.Message, true),
            ["IRoomPreferenceService.SearchRoomMessagesAsync"] = async s => (await _services.SearchRoomMessagesAsync(owner, s.Room, Word, null, null, null, 30).ConfigureAwait(false)).Status,
            ["IRoomPresenceService.SetTypingAsync"] = s => _services.SetTypingAsync(owner, s.Room, true, null),
            ["IRoomPresenceService.GetRoomReadStatesAsync"] = async s => (await _services.GetRoomReadStatesAsync(owner, s.Room).ConfigureAwait(false)).Status,
            ["IRoomReactionService.SetReactionAsync"] = s => _services.SetReactionAsync(owner, s.Room, s.Message, "\U0001F44D"),
            ["IRoomReactionService.RemoveReactionAsync"] = s => _services.RemoveReactionAsync(owner, s.Room, s.Message),
            ["IRoomSyncService.SyncRoomAsync"] = async s => (await _services.SyncRoomAsync(owner, s.Room, 0, 50).ConfigureAwait(false)).Status,
            ["IRoomSyncService.GetRoomHistoryAsync"] = async s => (await _services.GetRoomHistoryAsync(owner, s.Room, 0, 50).ConfigureAwait(false)).Status,
            ["IRoomSyncService.GetRoomHistoryAroundAsync"] = async s => (await _services.GetRoomHistoryAroundAsync(owner, s.Room, s.Message, 50).ConfigureAwait(false)).Status,
            ["IStorageService.RequestUploadAsync"] = async s => (await _storage.RequestUploadAsync(owner, new RequestObjectUploadCommand
            {
                Purpose = StorageObjectPurpose.ChatAttachment,
                RoomId = s.Room,
                OriginalFileName = "a.txt",
                ContentType = "text/plain",
                SizeBytes = 3,
            }).ConfigureAwait(false)).Status,
        };
    }

    public static TheoryData<string> OperationNames()
    {
        TheoryData<string> names = [];
        foreach (string name in new DeletedRoomAccessTests().Operations().Keys)
        {
            names.Add(name);
        }

        return names;
    }

    [Theory]
    [MemberData(nameof(OperationNames))]
    public async Task FormerMember_OfADeletedRoom_IsToldItDoesNotExist(string operation)
    {
        // The same call on a live room is answered otherwise, so NotFound below is the deletion and not a missing row.
        Seeded live = await this.SeedRoomAsync().ConfigureAwait(true);
        Assert.NotEqual(OpStatus.NotFound, await this.Operations()[operation](live).ConfigureAwait(true));

        Seeded deleted = await this.SeedRoomAsync().ConfigureAwait(true);
        await this.DeleteAsync(deleted.Room).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, await this.Operations()[operation](deleted).ConfigureAwait(true));
    }

    [Fact]
    public void EveryOperationThatTakesARoom_IsInTheTable()
    {
        // Not an operation on the room the parameter names.
        string[] excluded =
        [
            "IRoomAdministrationService.ListRoomsAsync", // the id is a paging cursor
            "IRoomMembershipService.ListPublicChannelsAsync", // the id is a paging cursor
            "IRoomOverseeService.ListOverseeRoomsAsync", // the id is a paging cursor, and oversee keeps deleted rooms
            "IRoomOverseeService.ReadOverseeRoomHistoryAsync", // oversee still reads a deleted room
            "IConversationLabelService.UpsertLabelAsync", // drops the room from the list; see its own test
            "IStorageService.RequestUploadLinkAsync", // the command can name a room, but only the organization's logo gets a link
        ];

        IEnumerable<string> found = typeof(IRoomSyncService).Assembly.GetTypes()
            .Where(t => t.IsInterface
                && t.Name.EndsWith("Service", StringComparison.Ordinal)
                && (t.Namespace!.StartsWith("Nx.Abstractions.Chat.", StringComparison.Ordinal) || t == typeof(IStorageService)))
            .SelectMany(t => t.GetMethods().Where(TakesARoom).Select(m => $"{t.Name}.{m.Name}"));

        Assert.Equal(
            this.Operations().Keys.Order(StringComparer.Ordinal),
            found.Except(excluded, StringComparer.Ordinal).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task ListsThatGoByMembership_LeaveADeletedRoomOut()
    {
        Seeded live = await this.SeedRoomAsync().ConfigureAwait(true);
        Seeded deleted = await this.SeedRoomAsync().ConfigureAwait(true);
        RequestContext owner = this.Context(_owner);
        UpsertConversationLabelResult label = await _services
            .UpsertLabelAsync(owner, new UpsertConversationLabelCommand { Name = "work", RoomIds = [live.Room, deleted.Room] })
            .ConfigureAwait(true);
        Assert.Equal(2, label.Label!.RoomIds.Count);

        await this.DeleteAsync(deleted.Room).ConfigureAwait(true);

        SyncConversationLabelsResult synced = await _services.SyncLabelsAsync(owner).ConfigureAwait(true);
        Assert.Equal([live.Room], Assert.Single(synced.Labels).RoomIds);
        UpsertConversationLabelResult saved = await _services
            .UpsertLabelAsync(owner, new UpsertConversationLabelCommand { LabelId = label.Label.Id, Name = "work", RoomIds = [deleted.Room, live.Room] })
            .ConfigureAwait(true);
        Assert.Equal([live.Room], saved.Label!.RoomIds);
        Assert.Equal([live.Room], await _chat.ListActiveMemberRoomIdsAsync(_organization, _owner).ConfigureAwait(true));
        Assert.Equal([live.Room], (await _services.SyncRoomsAsync(owner).ConfigureAwait(true)).Rooms.Select(r => r.RoomId));
        Assert.Equal([live.Room], (await _services.ListMutualGroupsAsync(owner, _member).ConfigureAwait(true)).Rooms.Select(r => r.RoomId));
        (OpStatus status, IReadOnlyList<MessageRecord> hits) = await _services
            .SearchRoomMessagesAsync(owner, RoomId.Empty, Word, null, null, null, 30)
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal([live.Room], hits.Select(m => m.RoomId).Distinct());
    }

    [Fact]
    public async Task FilesOfADeletedRoom_AreNeitherDownloadedNorForwarded()
    {
        Seeded deleted = await this.SeedRoomAsync().ConfigureAwait(true);
        Seeded live = await this.SeedRoomAsync().ConfigureAwait(true);
        RequestContext member = this.Context(_member);
        Assert.Equal(OpStatus.Ok, (await _storage.RequestDownloadAsync(member, deleted.Attachment).ConfigureAwait(true)).Status);

        await this.DeleteAsync(deleted.Room).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, (await _storage.RequestDownloadAsync(member, deleted.Attachment).ConfigureAwait(true)).Status);
        SendMessageResult forwarded = await _services
            .SendMessageAsync(member, new SendMessageCommand { RoomId = live.Room, ClientMessageId = Guid.CreateVersion7(), Body = "fwd", AttachmentObjectId = deleted.Attachment })
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.NotFound, forwarded.Status);
    }

    [Fact]
    public async Task ClosedRoom_IsStillReadAndItsFilesDownloaded()
    {
        Seeded closed = await this.SeedRoomAsync().ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await _administration.SetClosedAsync(this.Context(_owner), closed.Room, true).ConfigureAwait(true));
        RequestContext member = this.Context(_member);

        Assert.Equal(OpStatus.Ok, (await _services.SyncRoomAsync(member, closed.Room, 0, 50).ConfigureAwait(true)).Status);
        Assert.Contains((await _services.GetRoomHistoryAsync(member, closed.Room, 0, 50).ConfigureAwait(true)).Messages, m => m.Id == closed.Message);
        (OpStatus status, IReadOnlyList<MessageRecord> hits) = await _services
            .SearchRoomMessagesAsync(member, RoomId.Empty, Word, null, null, null, 30)
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, status);
        Assert.Contains(hits, m => m.Id == closed.Message);
        Assert.Equal(OpStatus.Ok, (await _storage.RequestDownloadAsync(member, closed.Attachment).ConfigureAwait(true)).Status);
    }

    private static bool TakesARoom(MethodInfo method)
        => method.GetParameters().Any(p => IsRoom(p.ParameterType) || p.ParameterType.GetProperties().Any(x => IsRoom(x.PropertyType)));

    private static bool IsRoom(Type type)
        => type == typeof(RoomId) || type == typeof(RoomId?) || type == typeof(IReadOnlyList<RoomId>);

    private async Task DeleteAsync(RoomId room)
        => Assert.Equal(OpStatus.Ok, await _services.DeleteRoomAsync(this.Context(_owner), room).ConfigureAwait(false));

    // A public channel, where a non-member would be told Forbidden, with an owner, a member, a message with a file and a note.
    private async Task<Seeded> SeedRoomAsync()
    {
        DateTimeOffset now = _time.GetUtcNow();
        RoomId room = RoomId.NewVersion7();
        _chat.SeedRoom(
            new RoomRecord
            {
                OrganizationId = _organization,
                Id = room,
                Kind = RoomKind.PublicChannel,
                Name = $"room-{room.Value:N}",
                CreatedBy = _owner,
                CreatedAt = now,
                MemberCount = 2,
            },
            new RoomMemberRecord { OrganizationId = _organization, RoomId = room, MemberId = _owner, Role = RoomMemberRole.Owner, JoinedAt = now },
            new RoomMemberRecord { OrganizationId = _organization, RoomId = room, MemberId = _member, Role = RoomMemberRole.Member, JoinedAt = now });

        StorageObjectId attachment = StorageObjectId.NewVersion7();
        await _objects.CreatePendingObjectAsync(_organization, new StorageObjectRecord
        {
            OrganizationId = _organization,
            Id = attachment,
            UploaderId = _owner,
            RoomId = room,
            Purpose = StorageObjectPurpose.ChatAttachment,
            ObjectKey = $"key/{attachment.Value:N}",
            OriginalFileName = "a.txt",
            ContentType = "text/plain",
            SizeBytes = 3,
            Status = StorageObjectStatus.Pending,
            CreatedAt = now,
        }).ConfigureAwait(false);
        Assert.True(await _objects.CommitObjectAsync(_organization, attachment, _owner, now).ConfigureAwait(false));

        RequestContext owner = this.Context(_owner);
        SendMessageResult sent = await _services
            .SendMessageAsync(owner, new SendMessageCommand { RoomId = room, ClientMessageId = Guid.CreateVersion7(), Body = $"{Word} figures", AttachmentObjectId = attachment })
            .ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, sent.Status);
        (OpStatus status, RoomBoardItemRecord? item) = await _services
            .UpsertRoomBoardItemAsync(owner, null, room, RoomBoardItemKind.Note, "note", "text", null, false)
            .ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, status);
        SendMessageResult poll = await _polls.CreatePollAsync(owner, Poll(room)).ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, poll.Status);
        return new Seeded(room, sent.MessageId, item!.Id, attachment, poll.MessageId);
    }

    private static CreatePollCommand Poll(RoomId room)
        => new() { RoomId = room, ClientMessageId = Guid.CreateVersion7(), Question = "lunch?", Options = ["yes", "no"] };

    private MemberId SeedMember(string displayName)
    {
        MemberId memberId = MemberId.NewVersion7();
        DateTimeOffset now = _time.GetUtcNow();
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

    // Every permission an owner holds and room administration, so no refusal below is for a missing permission.
    private RequestContext Context(MemberId memberId)
    {
        OrganizationRoleDefinition owner = SystemRoleCatalog.CreateSystemRoles(_organization, _time.GetUtcNow())
            .First(r => string.Equals(r.Slug, SystemRoleCatalog.OwnerSlug, StringComparison.Ordinal));
        OrganizationRoleDefinition all = owner with { Permissions = [.. owner.Permissions, Permissions.ChatRoomAdminister] };
        return new RequestContext(
            _organization,
            memberId,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Owner,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions([all]),
            1,
            0UL,
            CancellationToken.None);
    }

    private sealed class NoopRealtime : IRealtimePublisher
    {
        public Task PublishRoomMembersChangedAsync(OrganizationId organizationId, RoomId roomId, ulong? excludeConnectionKey = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public IRoomGroupWatch WatchMemberRooms(OrganizationId organizationId, MemberId memberId) => NoRoomGroupWatch.Instance;

        public Task PublishRoomMessageChangedAsync(OrganizationId organizationId, MessageRecord message, Nx.Abstractions.Persistence.Chat.Messages.MessageHiddenMembers hiddenFrom, RoomTimelineEventKind kind, ulong? excludedConnectionKey, CancellationToken ct = default) => Task.CompletedTask;

        public Task JoinAuthenticatedGroupsAsync(ulong connectionKey, OrganizationId organizationId, MemberId memberId, CancellationToken ct = default) => Task.CompletedTask;

        public Task JoinRoomGroupsAsync(ulong connectionKey, OrganizationId organizationId, IReadOnlyList<RoomId> roomIds, CancellationToken ct = default) => Task.CompletedTask;

        public Task AddMemberToRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, CancellationToken ct = default) => Task.CompletedTask;

        public Task RemoveMemberFromRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishRoomMessageCreatedAsync(OrganizationId organizationId, MessageRecord message, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishRoomListChangedAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, RoomListChangeKind changeKind, long lastReadSeq = 0, int mentionCount = 0, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishConversationLabelsChangedAsync(OrganizationId organizationId, MemberId memberId, IReadOnlyList<ConversationLabelRecord> labels, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishContactsChangedAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishOwnPollVoteAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, MessageId messageId, PollRecord poll, ulong exceptConnectionKey, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishPollChangedAsync(OrganizationId organizationId, RoomId roomId, MessageId messageId, PollRecord poll, Nx.Abstractions.Persistence.Chat.Messages.MessageHiddenMembers hiddenFrom, CancellationToken ct = default) => Task.CompletedTask;

        public Task DisconnectDeviceSessionAsync(OrganizationId organizationId, MemberId memberId, DeviceSessionId sessionId, Nx.Contracts.Identity.Sessions.SessionRevokeReason reason, CancellationToken ct = default) => Task.CompletedTask;

        public Task DisconnectMemberAsync(OrganizationId organizationId, MemberId memberId, Nx.Contracts.Identity.Sessions.SessionRevokeReason reason, CancellationToken ct = default) => Task.CompletedTask;

        public Task NotifyMemberPermissionsChangedAsync(OrganizationId organizationId, MemberId memberId, EffectivePermissionSet permissions, int permissionEpoch, CancellationToken ct = default) => Task.CompletedTask;
    }
}
