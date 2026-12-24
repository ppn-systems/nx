// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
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

public sealed class ContactRelationshipLifecycleTests
{
    private static readonly OrganizationId s_organizationA = new(Guid.Parse("01930000-0000-7000-8000-00000000a001"));
    private static readonly OrganizationId s_organizationB = new(Guid.Parse("01930000-0000-7000-8000-00000000a002"));
    private static readonly MemberId s_alice = new(Guid.Parse("01930000-0000-7000-8000-00000000a101"));
    private static readonly MemberId s_bob = new(Guid.Parse("01930000-0000-7000-8000-00000000a102"));
    private static readonly MemberId s_carol = new(Guid.Parse("01930000-0000-7000-8000-00000000a103"));
    private static readonly MemberId s_eve = new(Guid.Parse("01930000-0000-7000-8000-00000000a104"));
    private static readonly MemberId s_mallory = new(Guid.Parse("01930000-0000-7000-8000-00000000a201"));

    [Fact]
    public async Task RespondAccept_AfterCancel_ReturnsNotFound_AndCreatesNoFriendship()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        SendFriendRequestResult sent = await f.Service.SendFriendRequestAsync(f.Alice, s_bob, "hi", "chat").ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, sent.Status);

        Assert.Equal(OpStatus.Ok, await f.Service.CancelFriendRequestAsync(f.Alice, sent.RequestId).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await f.Service.RespondFriendRequestAsync(f.Bob, sent.RequestId, true).ConfigureAwait(true));

        foreach (RequestContext ctx in new[] { f.Alice, f.Bob })
        {
            SyncContactsResult sync = await f.Service.SyncContactsAsync(ctx).ConfigureAwait(true);
            Assert.Empty(sync.Friends);
            Assert.Empty(sync.IncomingRequests);
            Assert.Empty(sync.OutgoingRequests);
        }

        Assert.DoesNotContain(f.Realtime.ContactEvents, e => e.Kind == ContactsChangeKind.FriendRequestAccepted);
    }

    [Fact]
    public async Task Cancel_AfterAccept_ReturnsNotFound_AndFriendshipRemains()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        SendFriendRequestResult sent = await f.Service.SendFriendRequestAsync(f.Alice, s_bob, "hi", "chat").ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await f.Service.RespondFriendRequestAsync(f.Bob, sent.RequestId, true).ConfigureAwait(true));

        Assert.Equal(OpStatus.NotFound, await f.Service.CancelFriendRequestAsync(f.Alice, sent.RequestId).ConfigureAwait(true));

        SyncContactsResult sync = await f.Service.SyncContactsAsync(f.Alice).ConfigureAwait(true);
        FriendContactRecord friend = Assert.Single(sync.Friends);
        Assert.Equal(s_bob, friend.MemberId);
    }

    [Fact]
    public async Task RespondTwice_SecondCallReturnsNotFound()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        SendFriendRequestResult sent = await f.Service.SendFriendRequestAsync(f.Alice, s_bob, "hi", "chat").ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await f.Service.RespondFriendRequestAsync(f.Bob, sent.RequestId, true).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await f.Service.RespondFriendRequestAsync(f.Bob, sent.RequestId, true).ConfigureAwait(true));
    }

    [Fact]
    public async Task RespondOrCancel_ByTheWrongParty_ReturnsNotFound_AndRequestStaysPending()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        SendFriendRequestResult sent = await f.Service.SendFriendRequestAsync(f.Alice, s_bob, "hi", "chat").ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, await f.Service.RespondFriendRequestAsync(f.Alice, sent.RequestId, true).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await f.Service.RespondFriendRequestAsync(f.Carol, sent.RequestId, true).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await f.Service.CancelFriendRequestAsync(f.Bob, sent.RequestId).ConfigureAwait(true));

        SyncContactsResult bob = await f.Service.SyncContactsAsync(f.Bob).ConfigureAwait(true);
        Assert.Equal(sent.RequestId, Assert.Single(bob.IncomingRequests).Id);
        Assert.Empty(bob.Friends);
    }

    [Fact]
    public async Task OppositeDirectionRequest_AutoAccepts_AndPublishesAcceptedToBothWithPeerIdAsSubject()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        SendFriendRequestResult first = await f.Service.SendFriendRequestAsync(f.Alice, s_bob, "hi", "chat").ConfigureAwait(true);
        f.Realtime.ContactEvents.Clear();

        SendFriendRequestResult second = await f.Service.SendFriendRequestAsync(f.Bob, s_alice, "hello", "chat").ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, second.Status);
        Assert.True(second.AutoAccepted);
        Assert.Equal(first.RequestId, second.RequestId);
        List<(OrganizationId OrganizationId, MemberId MemberId, ContactsChangeKind Kind, Guid SubjectId)> accepted =
            [.. f.Realtime.ContactEvents.Where(e => e.Kind == ContactsChangeKind.FriendRequestAccepted)];
        Assert.Equal(2, accepted.Count);
        Assert.Contains(accepted, e => e.MemberId == s_bob && e.SubjectId == s_alice.Value);
        Assert.Contains(accepted, e => e.MemberId == s_alice && e.SubjectId == s_bob.Value);
    }

    [Fact]
    public async Task SendFriendRequest_SameDirectionTwice_ReturnsConflict()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, (await f.Service.SendFriendRequestAsync(f.Alice, s_bob, "hi", "chat").ConfigureAwait(true)).Status);

        Assert.Equal(OpStatus.Conflict, (await f.Service.SendFriendRequestAsync(f.Alice, s_bob, "hi", "chat").ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task SendFriendRequest_AlreadyFriends_ReturnsConflict()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        SendFriendRequestResult sent = await f.Service.SendFriendRequestAsync(f.Alice, s_bob, "hi", "chat").ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await f.Service.RespondFriendRequestAsync(f.Bob, sent.RequestId, true).ConfigureAwait(true));

        Assert.Equal(OpStatus.Conflict, (await f.Service.SendFriendRequestAsync(f.Alice, s_bob, "again", "chat").ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Conflict, (await f.Service.SendFriendRequestAsync(f.Bob, s_alice, "again", "chat").ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task SendFriendRequest_InvalidInputs()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, (await f.Service.SendFriendRequestAsync(f.Alice, default, "hi", "chat").ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await f.Service.SendFriendRequestAsync(f.Alice, s_alice, "hi", "chat").ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await f.Service.SendFriendRequestAsync(f.Alice, s_bob, new string('g', 301), "chat").ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await f.Service.SendFriendRequestAsync(f.Alice, s_bob, new string('g', 300), "chat").ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await f.Service.SendFriendRequestAsync(f.Alice, MemberId.NewVersion7(), "hi", "chat").ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await f.Service.SendFriendRequestAsync(f.Alice, s_eve, "hi", "chat").ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await f.Service.SendFriendRequestAsync(f.Eve, s_alice, "hi", "chat").ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task RemoveFriend_PublishesFriendRemovedToBoth_SecondRemoveReturnsNotFound_SelfReturnsInvalid()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        SendFriendRequestResult sent = await f.Service.SendFriendRequestAsync(f.Alice, s_bob, "hi", "chat").ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await f.Service.RespondFriendRequestAsync(f.Bob, sent.RequestId, true).ConfigureAwait(true));
        f.Realtime.ContactEvents.Clear();

        Assert.Equal(OpStatus.Ok, await f.Service.RemoveFriendAsync(f.Alice, s_bob).ConfigureAwait(true));

        Assert.Contains(f.Realtime.ContactEvents, e => e.MemberId == s_alice && e.Kind == ContactsChangeKind.FriendRemoved && e.SubjectId == s_bob.Value);
        Assert.Contains(f.Realtime.ContactEvents, e => e.MemberId == s_bob && e.Kind == ContactsChangeKind.FriendRemoved && e.SubjectId == s_alice.Value);
        Assert.Equal(OpStatus.NotFound, await f.Service.RemoveFriendAsync(f.Alice, s_bob).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await f.Service.RemoveFriendAsync(f.Alice, s_alice).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await f.Service.RemoveFriendAsync(f.Alice, default).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetStrangerMessagingPrivacy_PublishesPrivacyUpdatedToCallerOnly_AndSyncReflectsFlag()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await f.Service.SetStrangerMessagingPrivacyAsync(f.Alice, false).ConfigureAwait(true));

        (OrganizationId OrganizationId, MemberId MemberId, ContactsChangeKind Kind, Guid SubjectId) evt = Assert.Single(f.Realtime.ContactEvents);
        Assert.Equal(s_alice, evt.MemberId);
        Assert.Equal(ContactsChangeKind.PrivacyUpdated, evt.Kind);
        Assert.False((await f.Service.SyncContactsAsync(f.Alice).ConfigureAwait(true)).AllowStrangerMessages);

        Assert.Equal(OpStatus.Ok, await f.Service.SetStrangerMessagingPrivacyAsync(f.Alice, true).ConfigureAwait(true));
        Assert.True((await f.Service.SyncContactsAsync(f.Alice).ConfigureAwait(true)).AllowStrangerMessages);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public async Task DisabledCaller_AnyOperation_ReturnsForbidden(int operation)
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        RequestContext eve = f.Eve;
        ChatTestServices svc = f.Service;

        OpStatus status = operation switch
        {
            0 => (await svc.SyncContactsAsync(eve).ConfigureAwait(true)).Status,
            1 => (await svc.SendFriendRequestAsync(eve, s_alice, "hi", "chat").ConfigureAwait(true)).Status,
            2 => await svc.RespondFriendRequestAsync(eve, FriendRequestId.NewVersion7(), true).ConfigureAwait(true),
            3 => await svc.CancelFriendRequestAsync(eve, FriendRequestId.NewVersion7()).ConfigureAwait(true),
            4 => await svc.RemoveFriendAsync(eve, s_alice).ConfigureAwait(true),
            5 => await svc.SendRoomInvitationAsync(eve, RoomId.NewVersion7(), s_alice).ConfigureAwait(true),
            6 => await svc.RespondRoomInvitationAsync(eve, RoomInvitationId.NewVersion7(), true).ConfigureAwait(true),
            _ => await svc.SetStrangerMessagingPrivacyAsync(eve, false).ConfigureAwait(true),
        };

        Assert.Equal(OpStatus.Forbidden, status);
    }

    private sealed class Fixture
    {
        public required ChatTestServices Service { get; init; }

        public required RecordingRealtimePublisher Realtime { get; init; }

        public required RequestContext Alice { get; init; }

        public required RequestContext Bob { get; init; }

        public required RequestContext Carol { get; init; }

        public required RequestContext Eve { get; init; }

        public static async Task<Fixture> CreateAsync()
        {
            FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero));
            InMemoryIdentityStore identity = new();
            InMemoryChatStore chat = new(time, identity);
            RecordingRealtimePublisher realtime = new();

            await SeedAsync(identity, s_organizationA, s_alice, "alice@a.vn", MemberStatus.Active, time).ConfigureAwait(true);
            await SeedAsync(identity, s_organizationA, s_bob, "bob@a.vn", MemberStatus.Active, time).ConfigureAwait(true);
            await SeedAsync(identity, s_organizationA, s_carol, "carol@a.vn", MemberStatus.Active, time).ConfigureAwait(true);
            await SeedAsync(identity, s_organizationA, s_eve, "eve@a.vn", MemberStatus.Disabled, time).ConfigureAwait(true);
            await SeedAsync(identity, s_organizationB, s_mallory, "mallory@b.vn", MemberStatus.Active, time).ConfigureAwait(true);

            EffectivePermissionSet perms = Perms(s_organizationA, time.GetUtcNow());
            return new Fixture
            {
                Service = ChatRoomServiceComposer.Create(chat, identity, realtime, time),
                Realtime = realtime,
                Alice = Ctx(s_organizationA, s_alice, perms, 1),
                Bob = Ctx(s_organizationA, s_bob, perms, 2),
                Carol = Ctx(s_organizationA, s_carol, perms, 3),
                Eve = Ctx(s_organizationA, s_eve, perms, 4),
            };
        }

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

        public Task JoinAuthenticatedGroupsAsync(ulong connectionKey, OrganizationId organizationId, MemberId memberId, CancellationToken ct = default) => Task.CompletedTask;
        public Task JoinRoomGroupsAsync(ulong connectionKey, OrganizationId organizationId, IReadOnlyList<RoomId> roomIds, CancellationToken ct = default) => Task.CompletedTask;
        public Task AddMemberToRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, CancellationToken ct = default) => Task.CompletedTask;
        public Task RemoveMemberFromRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, CancellationToken ct = default) => Task.CompletedTask;
        public Task PublishRoomMessageChangedAsync(OrganizationId organizationId, MessageRecord message, MessageHiddenMembers hiddenFrom, RoomTimelineEventKind kind, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;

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
