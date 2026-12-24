// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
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

public sealed class RoomInvitationServiceTests
{
    private static readonly OrganizationId s_organization = new(Guid.Parse("01930000-0000-7000-8000-00000000b001"));
    private static readonly MemberId s_alice = new(Guid.Parse("01930000-0000-7000-8000-00000000b101"));
    private static readonly MemberId s_bob = new(Guid.Parse("01930000-0000-7000-8000-00000000b102"));
    private static readonly MemberId s_carol = new(Guid.Parse("01930000-0000-7000-8000-00000000b103"));
    private static readonly MemberId s_dave = new(Guid.Parse("01930000-0000-7000-8000-00000000b104"));
    private static readonly MemberId s_eve = new(Guid.Parse("01930000-0000-7000-8000-00000000b105"));
    private static readonly RoomId s_roomA = new(Guid.Parse("01930000-0000-7000-8000-00000000b201"));
    private static readonly RoomId s_roomPub = new(Guid.Parse("01930000-0000-7000-8000-00000000b202"));
    private static readonly RoomId s_roomDirect = new(Guid.Parse("01930000-0000-7000-8000-00000000b203"));
    private static readonly RoomId s_roomArchived = new(Guid.Parse("01930000-0000-7000-8000-00000000b204"));
    private static readonly RoomId s_roomNoHistory = new(Guid.Parse("01930000-0000-7000-8000-00000000b205"));

    [Fact]
    public async Task Send_CallerNotMemberOfPrivateChannel_ReturnsNotFound()
    {
        Fixture f = await Fixture.CreateAsync();

        Assert.Equal(OpStatus.NotFound, await f.Service.SendRoomInvitationAsync(f.Bob, s_roomA, s_carol).ConfigureAwait(true));
        Assert.Empty((await f.Service.SyncContactsAsync(f.Carol).ConfigureAwait(true)).RoomInvitations);
    }

    [Fact]
    public async Task Send_PublicChannelOwner_ReturnsOk()
    {
        Fixture f = await Fixture.CreateAsync();

        Assert.Equal(OpStatus.Ok, await f.Service.SendRoomInvitationAsync(f.Alice, s_roomPub, s_carol).ConfigureAwait(true));
    }

    [Fact]
    public async Task Send_DirectRoom_ReturnsInvalid()
    {
        Fixture f = await Fixture.CreateAsync();

        Assert.Equal(OpStatus.Invalid, await f.Service.SendRoomInvitationAsync(f.Alice, s_roomDirect, s_carol).ConfigureAwait(true));
    }

    [Fact]
    public async Task Send_ArchivedRoom_ReturnsNotFound()
    {
        Fixture f = await Fixture.CreateAsync();

        Assert.Equal(OpStatus.NotFound, await f.Service.SendRoomInvitationAsync(f.Alice, s_roomArchived, s_carol).ConfigureAwait(true));
    }

    [Fact]
    public async Task Send_PlainRoomMember_ReturnsForbidden()
    {
        Fixture f = await Fixture.CreateAsync();

        Assert.Equal(OpStatus.Forbidden, await f.Service.SendRoomInvitationAsync(f.Dave, s_roomA, s_carol).ConfigureAwait(true));
    }

    [Fact]
    public async Task Send_UnknownRoom_ReturnsNotFound()
    {
        Fixture f = await Fixture.CreateAsync();

        Assert.Equal(OpStatus.NotFound, await f.Service.SendRoomInvitationAsync(f.Alice, RoomId.NewVersion7(), s_carol).ConfigureAwait(true));
    }

    [Fact]
    public async Task Send_EmptyRoomOrSelfOrEmptyInvitee_ReturnsInvalid()
    {
        Fixture f = await Fixture.CreateAsync();

        Assert.Equal(OpStatus.Invalid, await f.Service.SendRoomInvitationAsync(f.Alice, default, s_carol).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await f.Service.SendRoomInvitationAsync(f.Alice, s_roomA, s_alice).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await f.Service.SendRoomInvitationAsync(f.Alice, s_roomA, default).ConfigureAwait(true));
    }

    [Fact]
    public async Task Send_InviteeAlreadyMember_ReturnsConflict()
    {
        Fixture f = await Fixture.CreateAsync();

        Assert.Equal(OpStatus.Conflict, await f.Service.SendRoomInvitationAsync(f.Alice, s_roomA, s_dave).ConfigureAwait(true));
    }

    [Fact]
    public async Task Send_DuplicatePending_ReturnsConflict()
    {
        Fixture f = await Fixture.CreateAsync();
        Assert.Equal(OpStatus.Ok, await f.Service.SendRoomInvitationAsync(f.Alice, s_roomA, s_bob).ConfigureAwait(true));

        Assert.Equal(OpStatus.Conflict, await f.Service.SendRoomInvitationAsync(f.Alice, s_roomA, s_bob).ConfigureAwait(true));
    }

    [Fact]
    public async Task Send_DisabledInvitee_ReturnsForbidden()
    {
        Fixture f = await Fixture.CreateAsync();

        Assert.Equal(OpStatus.Forbidden, await f.Service.SendRoomInvitationAsync(f.Alice, s_roomA, s_eve).ConfigureAwait(true));
    }

    [Fact]
    public async Task Send_UnknownInvitee_ReturnsNotFound()
    {
        Fixture f = await Fixture.CreateAsync();

        Assert.Equal(OpStatus.NotFound, await f.Service.SendRoomInvitationAsync(f.Alice, s_roomA, MemberId.NewVersion7()).ConfigureAwait(true));
    }

    [Fact]
    public async Task Send_PublishesRoomInvitationReceivedToInviteeOnly()
    {
        Fixture f = await Fixture.CreateAsync();

        Assert.Equal(OpStatus.Ok, await f.Service.SendRoomInvitationAsync(f.Alice, s_roomA, s_bob).ConfigureAwait(true));

        RoomInvitationRecord pending = Assert.Single((await f.Service.SyncContactsAsync(f.Bob).ConfigureAwait(true)).RoomInvitations);
        (OrganizationId OrganizationId, MemberId MemberId, ContactsChangeKind Kind, Guid SubjectId) evt = Assert.Single(f.Realtime.ContactEvents);
        Assert.Equal(s_bob, evt.MemberId);
        Assert.Equal(ContactsChangeKind.RoomInvitationReceived, evt.Kind);
        Assert.Equal(pending.Id.Value, evt.SubjectId);
    }

    [Fact]
    public async Task Accept_AddsMembership_JoinsRoomGroup_PublishesJoinedAndUpdatedToBothParties()
    {
        Fixture f = await Fixture.CreateAsync();
        Assert.Equal(OpStatus.Ok, await f.Service.SendRoomInvitationAsync(f.Alice, s_roomA, s_bob).ConfigureAwait(true));
        RoomInvitationRecord invite = Assert.Single((await f.Service.SyncContactsAsync(f.Bob).ConfigureAwait(true)).RoomInvitations);
        RoomRecord? room = await f.Chat.GetRoomAsync(s_organization, s_roomA).ConfigureAwait(true);
        Assert.NotNull(room);
        f.Realtime.ContactEvents.Clear();

        Assert.Equal(OpStatus.Ok, await f.Service.RespondRoomInvitationAsync(f.Bob, invite.Id, true).ConfigureAwait(true));

        Assert.NotNull(await f.Chat.GetRoomMemberAsync(s_organization, s_roomA, s_bob).ConfigureAwait(true));
        (MemberId MemberId, RoomId RoomId) join = Assert.Single(f.Realtime.GroupJoins);
        Assert.Equal((s_bob, s_roomA), join);
        (MemberId MemberId, RoomId RoomId, RoomListChangeKind Kind, int MetadataVersion) joined = Assert.Single(f.Realtime.RoomListEvents);
        Assert.Equal((s_bob, s_roomA, RoomListChangeKind.Joined, room.MetadataVersion), joined);
        Assert.Equal(2, f.Realtime.ContactEvents.Count);
        Assert.Equal((s_bob, ContactsChangeKind.RoomInvitationUpdated, invite.Id.Value), (f.Realtime.ContactEvents[0].MemberId, f.Realtime.ContactEvents[0].Kind, f.Realtime.ContactEvents[0].SubjectId));
        Assert.Equal((s_alice, ContactsChangeKind.RoomInvitationUpdated, invite.Id.Value), (f.Realtime.ContactEvents[1].MemberId, f.Realtime.ContactEvents[1].Kind, f.Realtime.ContactEvents[1].SubjectId));
        Assert.Empty((await f.Service.SyncContactsAsync(f.Bob).ConfigureAwait(true)).RoomInvitations);
    }

    [Fact]
    public async Task Decline_DoesNotAddMembership_NoJoinEffects_PublishesUpdatedToBothParties()
    {
        Fixture f = await Fixture.CreateAsync();
        Assert.Equal(OpStatus.Ok, await f.Service.SendRoomInvitationAsync(f.Alice, s_roomA, s_bob).ConfigureAwait(true));
        RoomInvitationRecord invite = Assert.Single((await f.Service.SyncContactsAsync(f.Bob).ConfigureAwait(true)).RoomInvitations);
        f.Realtime.ContactEvents.Clear();

        Assert.Equal(OpStatus.Ok, await f.Service.RespondRoomInvitationAsync(f.Bob, invite.Id, false).ConfigureAwait(true));

        Assert.Null(await f.Chat.GetRoomMemberAsync(s_organization, s_roomA, s_bob).ConfigureAwait(true));
        Assert.Empty(f.Realtime.GroupJoins);
        Assert.Empty(f.Realtime.RoomListEvents);
        Assert.Equal(2, f.Realtime.ContactEvents.Count);
        Assert.All(f.Realtime.ContactEvents, e => Assert.Equal(ContactsChangeKind.RoomInvitationUpdated, e.Kind));
        Assert.Contains(f.Realtime.ContactEvents, e => e.MemberId == s_bob && e.SubjectId == invite.Id.Value);
        Assert.Contains(f.Realtime.ContactEvents, e => e.MemberId == s_alice && e.SubjectId == invite.Id.Value);
    }

    [Fact]
    public async Task Respond_TwiceOrByAnotherMember_ReturnsNotFound()
    {
        Fixture f = await Fixture.CreateAsync();
        Assert.Equal(OpStatus.Ok, await f.Service.SendRoomInvitationAsync(f.Alice, s_roomA, s_bob).ConfigureAwait(true));
        RoomInvitationRecord invite = Assert.Single((await f.Service.SyncContactsAsync(f.Bob).ConfigureAwait(true)).RoomInvitations);

        Assert.Equal(OpStatus.NotFound, await f.Service.RespondRoomInvitationAsync(f.Carol, invite.Id, true).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await f.Service.RespondRoomInvitationAsync(f.Bob, invite.Id, true).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await f.Service.RespondRoomInvitationAsync(f.Bob, invite.Id, true).ConfigureAwait(true));
    }

    [Fact]
    public async Task Respond_EmptyInvitationId_ReturnsInvalid()
    {
        Fixture f = await Fixture.CreateAsync();

        Assert.Equal(OpStatus.Invalid, await f.Service.RespondRoomInvitationAsync(f.Bob, default, true).ConfigureAwait(true));
    }

    [Fact]
    public async Task Respond_DisabledCaller_ReturnsForbidden()
    {
        Fixture f = await Fixture.CreateAsync();

        Assert.Equal(OpStatus.Forbidden, await f.Service.RespondRoomInvitationAsync(f.Eve, RoomInvitationId.NewVersion7(), true).ConfigureAwait(true));
    }

    [Fact]
    public async Task Accept_RoomWithoutNewMemberHistory_ClearsHistoryUpToLastSeq()
    {
        Fixture f = await Fixture.CreateAsync();
        Assert.Equal(OpStatus.Ok, await f.Service.SendRoomInvitationAsync(f.Alice, s_roomNoHistory, s_bob).ConfigureAwait(true));
        RoomInvitationRecord invite = Assert.Single((await f.Service.SyncContactsAsync(f.Bob).ConfigureAwait(true)).RoomInvitations);

        Assert.Equal(OpStatus.Ok, await f.Service.RespondRoomInvitationAsync(f.Bob, invite.Id, true).ConfigureAwait(true));

        RoomMemberRecord? membership = await f.Chat.GetRoomMemberAsync(s_organization, s_roomNoHistory, s_bob).ConfigureAwait(true);
        Assert.NotNull(membership);
        Assert.Equal(5, membership.ClearedBeforeSeq);
    }

    private sealed class Fixture
    {
        public required ChatTestServices Service { get; init; }

        public required RecordingRealtimePublisher Realtime { get; init; }

        public required RequestContext Alice { get; init; }

        public required RequestContext Bob { get; init; }

        public required RequestContext Carol { get; init; }

        public required RequestContext Dave { get; init; }

        public required InMemoryChatStore Chat { get; init; }

        public required RequestContext Eve { get; init; }

        public static async Task<Fixture> CreateAsync()
        {
            FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero));
            InMemoryIdentityStore identity = new();
            InMemoryChatStore chat = new(time, identity);
            RecordingRealtimePublisher realtime = new();

            await SeedAsync(identity, s_organization, s_alice, "alice@a.vn", MemberStatus.Active, time).ConfigureAwait(true);
            await SeedAsync(identity, s_organization, s_bob, "bob@a.vn", MemberStatus.Active, time).ConfigureAwait(true);
            await SeedAsync(identity, s_organization, s_carol, "carol@a.vn", MemberStatus.Active, time).ConfigureAwait(true);
            await SeedAsync(identity, s_organization, s_dave, "dave@a.vn", MemberStatus.Active, time).ConfigureAwait(true);
            await SeedAsync(identity, s_organization, s_eve, "eve@a.vn", MemberStatus.Disabled, time).ConfigureAwait(true);

            DateTimeOffset now = time.GetUtcNow();
            chat.SeedRoom(Room(s_roomA, RoomKind.PrivateChannel, now), Member(s_roomA, s_alice, RoomMemberRole.Owner, now), Member(s_roomA, s_dave, RoomMemberRole.Member, now));
            chat.SeedRoom(Room(s_roomPub, RoomKind.PublicChannel, now), Member(s_roomPub, s_alice, RoomMemberRole.Owner, now));
            chat.SeedRoom(Room(s_roomDirect, RoomKind.Direct, now), Member(s_roomDirect, s_alice, RoomMemberRole.Member, now));
            chat.SeedRoom(Room(s_roomArchived, RoomKind.PrivateChannel, now) with { ArchivedAt = now }, Member(s_roomArchived, s_alice, RoomMemberRole.Owner, now));
            chat.SeedRoom(Room(s_roomNoHistory, RoomKind.PrivateChannel, now) with { AllowNewMemberHistory = false, LastSeq = 5 }, Member(s_roomNoHistory, s_alice, RoomMemberRole.Owner, now));

            EffectivePermissionSet perms = Perms(s_organization, time.GetUtcNow());
            return new Fixture
            {
                Service = ChatRoomServiceComposer.Create(chat, identity, realtime, time),
                Realtime = realtime,
                Alice = Ctx(s_organization, s_alice, perms, 1),
                Bob = Ctx(s_organization, s_bob, perms, 2),
                Carol = Ctx(s_organization, s_carol, perms, 3),
                Eve = Ctx(s_organization, s_eve, perms, 4),
                Dave = Ctx(s_organization, s_dave, perms, 5),
                Chat = chat,
            };
        }

        private static RoomRecord Room(RoomId id, RoomKind kind, DateTimeOffset now)
            => new()
            {
                OrganizationId = s_organization,
                Id = id,
                Kind = kind,
                Name = "room",
                MemberCount = 1,
                CreatedBy = s_alice,
                CreatedAt = now,
            };

        private static RoomMemberRecord Member(RoomId roomId, MemberId memberId, RoomMemberRole role, DateTimeOffset now)
            => new()
            {
                OrganizationId = s_organization,
                RoomId = roomId,
                MemberId = memberId,
                Role = role,
                JoinedAt = now,
            };

        private static RequestContext Ctx(OrganizationId organization, MemberId member, EffectivePermissionSet perms, ulong key)
            => new() { OrganizationId = organization, MemberId = member, Permissions = perms, ConnectionKey = key };

        private static EffectivePermissionSet Perms(OrganizationId organizationId, DateTimeOffset now)
            => EffectivePermissionSet.FromDefinitions(
            [
                new OrganizationRoleDefinition
                {
                    OrganizationId = organizationId,
                    Id = RoleId.NewVersion7(),
                    Slug = "member",
                    DisplayName = "Member",
                    Priority = 100,
                    AuthorityTier = PermissionLevel.USER,
                    IsSystem = true,
                    Permissions = [Permissions.SessionManageOwn, Permissions.ChatDirectOpen, Permissions.ChatMessagePost, Permissions.ChatRoomManageMembers],
                    Inherits = [],
                    CreatedAt = now,
                },
            ]);

        private static Task SeedAsync(InMemoryIdentityStore store, OrganizationId organizationId, MemberId memberId, string email, MemberStatus status, TimeProvider time)
            => store.CreateProvisionedMemberAsync(
                organizationId,
                new MemberRecord
                {
                    OrganizationId = organizationId,
                    Id = memberId,
                    DisplayName = email,
                    EmailNormalized = email,
                    Role = OrganizationRole.Member,
                    Status = status,
                    PasswordHash = "pbkdf2-test",
                    CreatedAt = time.GetUtcNow(),
                },
                [],
                new AuditLogEntry
                {
                    OrganizationId = organizationId,
                    Id = Guid.CreateVersion7(),
                    ActorMemberId = memberId,
                    TargetMemberId = memberId,
                    Action = AuditAction.MemberProvisioned,
                    CreatedAt = time.GetUtcNow(),
                });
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

        public List<(OrganizationId OrganizationId, MemberId MemberId, ContactsChangeKind Kind, Guid SubjectId)> ContactEvents { get; } = [];

        public List<(MemberId MemberId, RoomId RoomId)> GroupJoins { get; } = [];

        public List<(MemberId MemberId, RoomId RoomId, RoomListChangeKind Kind, int MetadataVersion)> RoomListEvents { get; } = [];

        public Task JoinAuthenticatedGroupsAsync(ulong connectionKey, OrganizationId organizationId, MemberId memberId, CancellationToken ct = default) => Task.CompletedTask;
        public Task JoinRoomGroupsAsync(ulong connectionKey, OrganizationId organizationId, IReadOnlyList<RoomId> roomIds, CancellationToken ct = default) => Task.CompletedTask;
        public Task AddMemberToRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, CancellationToken ct = default)
        {
            _ = ct;
            this.GroupJoins.Add((memberId, roomId));
            return Task.CompletedTask;
        }

        public Task RemoveMemberFromRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, CancellationToken ct = default) => Task.CompletedTask;
        public Task PublishRoomMessageChangedAsync(OrganizationId organizationId, MessageRecord message, MessageHiddenMembers hiddenFrom, RoomTimelineEventKind kind, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishRoomMessageCreatedAsync(OrganizationId organizationId, MessageRecord message, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;
        public Task PublishRoomListChangedAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, RoomListChangeKind changeKind, long lastReadSeq = 0, int mentionCount = 0, int metadataVersion = 0, CancellationToken ct = default)
        {
            _ = ct;
            this.RoomListEvents.Add((memberId, roomId, changeKind, metadataVersion));
            return Task.CompletedTask;
        }

        public Task PublishConversationLabelsChangedAsync(OrganizationId organizationId, MemberId memberId, IReadOnlyList<ConversationLabelRecord> labels, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishContactsChangedAsync(OrganizationId organizationId, MemberId memberId, ContactsChangeKind changeKind, Guid subjectId, CancellationToken ct = default)
        {
            _ = ct;
            this.ContactEvents.Add((organizationId, memberId, changeKind, subjectId));
            return Task.CompletedTask;
        }

        public Task DisconnectDeviceSessionAsync(OrganizationId organizationId, MemberId memberId, DeviceSessionId sessionId, SessionRevokeReason reason, CancellationToken ct = default) => Task.CompletedTask;
        public Task DisconnectMemberAsync(OrganizationId organizationId, MemberId memberId, SessionRevokeReason reason, CancellationToken ct = default) => Task.CompletedTask;
        public Task NotifyMemberPermissionsChangedAsync(OrganizationId organizationId, MemberId memberId, EffectivePermissionSet permissions, int permissionEpoch, CancellationToken ct = default) => Task.CompletedTask;
    }
}
