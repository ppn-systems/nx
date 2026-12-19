// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Chat;
using Nx.Abstractions.Context;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat;
using Nx.Contracts.Chat;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

public sealed class ContactRelationshipServiceTests
{
    [Fact]
    public async Task Contacts_FriendLifecycle_MutualAutoAccept_AndStrangerPrivacyEnforcement()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 2, 0, 0, TimeSpan.Zero));
        InMemoryIdentityStore identityStore = new();
        InMemoryChatStore chatStore = new(time);
        RecordingRealtimePublisher realtime = new();

        OrganizationId orgA = new(Guid.Parse("01930000-0000-7000-8000-00000000c001"));
        MemberId aliceA = new(Guid.Parse("01930000-0000-7000-8000-00000000c101"));
        MemberId bobA = new(Guid.Parse("01930000-0000-7000-8000-00000000c102"));
        MemberId daveA = new(Guid.Parse("01930000-0000-7000-8000-00000000c103"));

        await SeedActiveMemberAsync(identityStore, orgA, aliceA, "Alice A", "alice@orga.vn", time).ConfigureAwait(true);
        await SeedActiveMemberAsync(identityStore, orgA, bobA, "Bob A", "bob@orga.vn", time).ConfigureAwait(true);
        await SeedActiveMemberAsync(identityStore, orgA, daveA, "Dave A", "dave@orga.vn", time).ConfigureAwait(true);

        ChatRoomService service = ChatRoomServiceComposer.Create(
            chatStore,
            identityStore,
            realtime,
            time);

        EffectivePermissionSet memberPerms = CreateMemberPermissions(orgA, time.GetUtcNow());
        RequestContext ctxAlice = new() { OrganizationId = orgA, MemberId = aliceA, Permissions = memberPerms, ConnectionKey = 1 };
        RequestContext ctxBob = new() { OrganizationId = orgA, MemberId = bobA, Permissions = memberPerms, ConnectionKey = 2 };
        RequestContext ctxDave = new() { OrganizationId = orgA, MemberId = daveA, Permissions = memberPerms, ConnectionKey = 3 };

        // 1. Alice sends friend request to Bob -> Bob receives notification & sees incoming request.
        SendFriendRequestResult sentReq = await service
            .SendFriendRequestAsync(ctxAlice, bobA, "Xin chào Bob", "directory")
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, sentReq.Status);
        Assert.False(sentReq.AutoAccepted);
        Assert.Contains(realtime.ContactEvents, e => e.MemberId == bobA && e.Kind == ContactsChangeKind.FriendRequestReceived);

        SyncContactsResult bobSync = await service.SyncContactsAsync(ctxBob).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, bobSync.Status);
        _ = Assert.Single(bobSync.IncomingRequests);

        // 2. Mutual pending request auto-accepts when Bob sends a request back to Alice.
        SendFriendRequestResult mutualReq = await service
            .SendFriendRequestAsync(ctxBob, aliceA, "Chào lại nhé", "directory")
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, mutualReq.Status);
        Assert.True(mutualReq.AutoAccepted);

        SyncContactsResult aliceAfterMutual = await service.SyncContactsAsync(ctxAlice).ConfigureAwait(true);
        _ = Assert.Single(aliceAfterMutual.Friends);
        Assert.Equal(bobA, aliceAfterMutual.Friends[0].MemberId);

        // 3. Dave blocks stranger messages -> non-friend Alice cannot send 1-1 DM until accepted as friend.
        Assert.Equal(OpStatus.Ok, await service.SetStrangerMessagingPrivacyAsync(ctxDave, false).ConfigureAwait(true));
        OpenRoomResult dmDave = await service.OpenDirectRoomAsync(ctxAlice, daveA).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, dmDave.Status);

        SendMessageResult blockedSend = await service.SendMessageAsync(
            ctxAlice,
            new SendMessageCommand
            {
                RoomId = dmDave.RoomId,
                ClientMessageId = Guid.CreateVersion7(),
                Body = "Chào Dave",
            }).ConfigureAwait(true);
        Assert.Equal(OpStatus.Forbidden, blockedSend.Status);

        // Alice sends friend request to Dave and Dave accepts -> Alice can now message Dave.
        SendFriendRequestResult daveReq = await service
            .SendFriendRequestAsync(ctxAlice, daveA, "Kết bạn nhé Dave", "chat")
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, daveReq.Status);
        Assert.Equal(OpStatus.Ok, await service.RespondFriendRequestAsync(ctxDave, daveReq.RequestId, true).ConfigureAwait(true));

        SendMessageResult allowedSend = await service.SendMessageAsync(
            ctxAlice,
            new SendMessageCommand
            {
                RoomId = dmDave.RoomId,
                ClientMessageId = Guid.CreateVersion7(),
                Body = "Giờ mình đã là bạn bè!",
            }).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, allowedSend.Status);

        // Removing Dave as friend restores the stranger block.
        Assert.Equal(OpStatus.Ok, await service.RemoveFriendAsync(ctxAlice, daveA).ConfigureAwait(true));
        SendMessageResult blockedAgain = await service.SendMessageAsync(
            ctxAlice,
            new SendMessageCommand
            {
                RoomId = dmDave.RoomId,
                ClientMessageId = Guid.CreateVersion7(),
                Body = "Tin nhắn sau khi xóa bạn",
            }).ConfigureAwait(true);
        Assert.Equal(OpStatus.Forbidden, blockedAgain.Status);
    }

    [Fact]
    public async Task Contacts_RoomInvitations_AndCrossOrganizationIsolation()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 2, 15, 0, TimeSpan.Zero));
        InMemoryIdentityStore identityStore = new();
        InMemoryChatStore chatStore = new(time);
        RecordingRealtimePublisher realtime = new();

        OrganizationId orgA = new(Guid.Parse("01930000-0000-7000-8000-00000000d001"));
        OrganizationId orgB = new(Guid.Parse("01930000-0000-7000-8000-00000000e001"));
        MemberId aliceA = new(Guid.Parse("01930000-0000-7000-8000-00000000d101"));
        MemberId bobA = new(Guid.Parse("01930000-0000-7000-8000-00000000d102"));
        MemberId carolB = new(Guid.Parse("01930000-0000-7000-8000-00000000e101"));

        await SeedActiveMemberAsync(identityStore, orgA, aliceA, "Alice A", "alice@orga.vn", time).ConfigureAwait(true);
        await SeedActiveMemberAsync(identityStore, orgA, bobA, "Bob A", "bob@orga.vn", time).ConfigureAwait(true);
        await SeedActiveMemberAsync(identityStore, orgB, carolB, "Carol B", "carol@orgb.vn", time).ConfigureAwait(true);

        RoomId roomA = new(Guid.Parse("01930000-0000-7000-8000-00000000d201"));
        chatStore.SeedRoom(
            new RoomRecord
            {
                OrganizationId = orgA,
                Id = roomA,
                Kind = RoomKind.PrivateChannel,
                Name = "Nhóm Org A",
                MemberCount = 1,
                CreatedBy = aliceA,
                CreatedAt = time.GetUtcNow(),
            },
            new RoomMemberRecord
            {
                OrganizationId = orgA,
                RoomId = roomA,
                MemberId = aliceA,
                Role = RoomMemberRole.Owner,
                JoinedAt = time.GetUtcNow(),
            });

        ChatRoomService service = ChatRoomServiceComposer.Create(
            chatStore,
            identityStore,
            realtime,
            time);

        RequestContext ctxAlice = new()
        {
            OrganizationId = orgA,
            MemberId = aliceA,
            Permissions = CreateMemberPermissions(orgA, time.GetUtcNow()),
            ConnectionKey = 10,
        };
        RequestContext ctxBob = new()
        {
            OrganizationId = orgA,
            MemberId = bobA,
            Permissions = CreateMemberPermissions(orgA, time.GetUtcNow()),
            ConnectionKey = 11,
        };
        RequestContext ctxCarol = new()
        {
            OrganizationId = orgB,
            MemberId = carolB,
            Permissions = CreateMemberPermissions(orgB, time.GetUtcNow()),
            ConnectionKey = 20,
        };

        // Cross-org friending and room invitations are strictly rejected with NotFound.
        SendFriendRequestResult crossFriend = await service
            .SendFriendRequestAsync(ctxAlice, carolB, "Chào", "directory")
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.NotFound, crossFriend.Status);

        OpStatus crossInvite = await service
            .SendRoomInvitationAsync(ctxAlice, roomA, carolB)
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.NotFound, crossInvite);

        // Intra-org friend request and room invitation cannot be touched by Org B.
        SendFriendRequestResult reqA = await service
            .SendFriendRequestAsync(ctxAlice, bobA, "Chào Bob", "directory")
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, reqA.Status);
        Assert.Equal(OpStatus.NotFound, await service.RespondFriendRequestAsync(ctxCarol, reqA.RequestId, true).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await service.CancelFriendRequestAsync(ctxCarol, reqA.RequestId).ConfigureAwait(true));

        // Intra-org group invitation: Alice invites Bob -> Bob accepts -> Bob joins roomA.
        Assert.Equal(OpStatus.Ok, await service.SendRoomInvitationAsync(ctxAlice, roomA, bobA).ConfigureAwait(true));
        SyncContactsResult bobSync = await service.SyncContactsAsync(ctxBob).ConfigureAwait(true);
        RoomInvitationRecord invite = Assert.Single(bobSync.RoomInvitations);
        Assert.Equal(roomA, invite.RoomId);

        // Carol (Org B) cannot accept or reject Org A's invitation.
        Assert.Equal(OpStatus.NotFound, await service.RespondRoomInvitationAsync(ctxCarol, invite.Id, true).ConfigureAwait(true));

        Assert.Equal(OpStatus.Ok, await service.RespondRoomInvitationAsync(ctxBob, invite.Id, true).ConfigureAwait(true));
        RoomMemberRecord? bobMembership = await chatStore.GetRoomMemberAsync(orgA, roomA, bobA).ConfigureAwait(true);
        Assert.NotNull(bobMembership);

        SyncContactsResult carolSync = await service.SyncContactsAsync(ctxCarol).ConfigureAwait(true);
        Assert.Empty(carolSync.Friends);
        Assert.Empty(carolSync.IncomingRequests);
        Assert.Empty(carolSync.RoomInvitations);
    }

    private static EffectivePermissionSet CreateMemberPermissions(OrganizationId orgId, DateTimeOffset now)
        => EffectivePermissionSet.FromDefinitions(
        [
            new OrganizationRoleDefinition
            {
                OrganizationId = orgId,
                Id = RoleId.NewVersion7(),
                Slug = "member",
                DisplayName = "Member",
                Priority = 100,
                AuthorityTier = PermissionLevel.USER,
                IsSystem = true,
                Permissions =
                [
                    Permissions.SessionManageOwn,
                    Permissions.ChatDirectOpen,
                    Permissions.ChatMessagePost,
                    Permissions.ChatRoomManageMembers,
                ],
                Inherits = [],
                CreatedAt = now,
            },
        ]);

    private static Task SeedActiveMemberAsync(
        InMemoryIdentityStore store,
        OrganizationId orgId,
        MemberId memberId,
        string displayName,
        string email,
        TimeProvider time)
        => store.CreateProvisionedMemberAsync(
            orgId,
            new MemberRecord
            {
                OrganizationId = orgId,
                Id = memberId,
                DisplayName = displayName,
                EmailNormalized = email,
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                PasswordHash = "pbkdf2-test",
                CreatedAt = time.GetUtcNow(),
            },
            [],
            new AuditLogEntry
            {
                OrganizationId = orgId,
                Id = Guid.CreateVersion7(),
                ActorMemberId = memberId,
                TargetMemberId = memberId,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = time.GetUtcNow(),
            });

    private sealed class RecordingRealtimePublisher : IRealtimePublisher
    {
        public List<(OrganizationId OrgId, MemberId MemberId, ContactsChangeKind Kind, Guid SubjectId)> ContactEvents { get; } = [];

        public Task JoinAuthenticatedGroupsAsync(ulong connectionKey, OrganizationId organizationId, MemberId memberId, CancellationToken ct = default) => Task.CompletedTask;
        public Task JoinRoomGroupsAsync(ulong connectionKey, OrganizationId organizationId, IReadOnlyList<RoomId> roomIds, CancellationToken ct = default) => Task.CompletedTask;
        public Task AddMemberToRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, CancellationToken ct = default) => Task.CompletedTask;
        public Task RemoveMemberFromRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, CancellationToken ct = default) => Task.CompletedTask;
        public Task PublishRoomMessageChangedAsync(OrganizationId organizationId, MessageRecord message, RoomTimelineEventKind kind, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishRoomMessageCreatedAsync(OrganizationId organizationId, MessageRecord message, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;
        public Task PublishRoomListChangedAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, RoomListChangeKind changeKind, long lastReadSeq = 0, int mentionCount = 0, int metadataVersion = 0, CancellationToken ct = default) => Task.CompletedTask;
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
