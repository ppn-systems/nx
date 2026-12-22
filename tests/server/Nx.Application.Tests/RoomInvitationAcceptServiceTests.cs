// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Chat;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat;
using Nx.Contracts.Chat.Contacts;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

public sealed class RoomInvitationAcceptServiceTests
{
    private static readonly OrganizationId s_organization = new(Guid.Parse("01930000-0000-7000-8000-00000000c001"));
    private static readonly MemberId s_invitee = new(Guid.Parse("01930000-0000-7000-8000-00000000c101"));
    private static readonly MemberId s_inviter = new(Guid.Parse("01930000-0000-7000-8000-00000000c102"));
    private static readonly RoomId s_room = new(Guid.Parse("01930000-0000-7000-8000-00000000c201"));
    private static readonly RoomInvitationId s_invitation = new(Guid.Parse("01930000-0000-7000-8000-00000000c301"));

    [Fact]
    public async Task Accept_StoreNotFound_ReturnsNotFound_NoEffects()
    {
        Fixture f = Fixture.Create(RoomInvitationAcceptResult.NotFound);

        Assert.Equal(OpStatus.NotFound, await f.Service.RespondRoomInvitationAsync(f.Context, s_invitation, accept: true).ConfigureAwait(true));

        f.AssertNoEffects();
    }

    [Fact]
    public async Task Accept_StoreRoomUnavailable_ReturnsNotFound_NoEffects()
    {
        Fixture f = Fixture.Create(RoomInvitationAcceptResult.RoomUnavailable);

        Assert.Equal(OpStatus.NotFound, await f.Service.RespondRoomInvitationAsync(f.Context, s_invitation, accept: true).ConfigureAwait(true));

        f.AssertNoEffects();
    }

    [Fact]
    public async Task Accept_Accepted_ReturnsOk_JoinsGroupOnce_PublishesJoinedWithLockTimeMetadataVersion_ThenUpdatedToCallerThenInviter()
    {
        Fixture f = Fixture.Create(Fixture.Accepted(memberAdded: true, allowHistory: true, lastSeq: 7, metaVer: 9));

        Assert.Equal(OpStatus.Ok, await f.Service.RespondRoomInvitationAsync(f.Context, s_invitation, accept: true).ConfigureAwait(true));

        await f.Groups.Received(1).AddMemberToRoomGroupAsync(s_organization, s_invitee, s_room, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal(
            [
                $"room:{s_invitee.Value}:{s_room.Value}:{RoomListChangeKind.Joined}:9",
                $"contacts:{s_invitee.Value}:{ContactsChangeKind.RoomInvitationUpdated}:{s_invitation.Value}",
                $"contacts:{s_inviter.Value}:{ContactsChangeKind.RoomInvitationUpdated}:{s_invitation.Value}",
            ],
            f.Notifier.Events);
    }

    [Fact]
    public async Task Accept_Accepted_NeverCallsRoomStoreGetRoomOrAddRoomMembers()
    {
        Fixture f = Fixture.Create(Fixture.Accepted(memberAdded: true, allowHistory: true, lastSeq: 0, metaVer: 1));

        Assert.Equal(OpStatus.Ok, await f.Service.RespondRoomInvitationAsync(f.Context, s_invitation, accept: true).ConfigureAwait(true));

        _ = await f.Rooms.DidNotReceiveWithAnyArgs().GetRoomAsync(default, default, default).ConfigureAwait(true);
        _ = await f.Rooms.DidNotReceiveWithAnyArgs().AddRoomMembersAsync(default, default, default!, default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task Accept_MemberAdded_NoNewMemberHistory_ClearsHistoryUpToRoomLastSeq()
    {
        Fixture f = Fixture.Create(Fixture.Accepted(memberAdded: true, allowHistory: false, lastSeq: 5, metaVer: 1));

        Assert.Equal(OpStatus.Ok, await f.Service.RespondRoomInvitationAsync(f.Context, s_invitation, accept: true).ConfigureAwait(true));

        _ = await f.Preferences.Received(1).ClearRoomHistoryAsync(s_organization, s_room, s_invitee, 5L, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Accept_MemberAdded_AllowNewMemberHistory_DoesNotClear()
    {
        Fixture f = Fixture.Create(Fixture.Accepted(memberAdded: true, allowHistory: true, lastSeq: 5, metaVer: 1));

        Assert.Equal(OpStatus.Ok, await f.Service.RespondRoomInvitationAsync(f.Context, s_invitation, accept: true).ConfigureAwait(true));

        _ = await f.Preferences.DidNotReceiveWithAnyArgs().ClearRoomHistoryAsync(default, default, default, default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task Accept_RoomLastSeqZero_DoesNotClear()
    {
        Fixture f = Fixture.Create(Fixture.Accepted(memberAdded: true, allowHistory: false, lastSeq: 0, metaVer: 1));

        Assert.Equal(OpStatus.Ok, await f.Service.RespondRoomInvitationAsync(f.Context, s_invitation, accept: true).ConfigureAwait(true));

        _ = await f.Preferences.DidNotReceiveWithAnyArgs().ClearRoomHistoryAsync(default, default, default, default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task Accept_MemberNotAdded_AlreadyMember_StillOk_JoinsGroupAndPublishes_NoClear()
    {
        Fixture f = Fixture.Create(Fixture.Accepted(memberAdded: false, allowHistory: false, lastSeq: 5, metaVer: 3));

        Assert.Equal(OpStatus.Ok, await f.Service.RespondRoomInvitationAsync(f.Context, s_invitation, accept: true).ConfigureAwait(true));

        _ = await f.Preferences.DidNotReceiveWithAnyArgs().ClearRoomHistoryAsync(default, default, default, default, default).ConfigureAwait(true);
        await f.Groups.Received(1).AddMemberToRoomGroupAsync(s_organization, s_invitee, s_room, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Contains($"room:{s_invitee.Value}:{s_room.Value}:{RoomListChangeKind.Joined}:3", f.Notifier.Events);
    }

    [Fact]
    public async Task Accept_PreferenceStoreNull_DoesNotThrow()
    {
        Fixture f = Fixture.Create(Fixture.Accepted(memberAdded: true, allowHistory: false, lastSeq: 5, metaVer: 1), withPreferences: false);

        Assert.Equal(OpStatus.Ok, await f.Service.RespondRoomInvitationAsync(f.Context, s_invitation, accept: true).ConfigureAwait(true));
    }

    [Fact]
    public async Task Accept_InviterEmpty_PublishesUpdatedToCallerOnly()
    {
        RoomInvitationAcceptResult result = Fixture.Accepted(memberAdded: true, allowHistory: true, lastSeq: 1, metaVer: 1) with { InviterId = MemberId.Empty };
        Fixture f = Fixture.Create(result);

        Assert.Equal(OpStatus.Ok, await f.Service.RespondRoomInvitationAsync(f.Context, s_invitation, accept: true).ConfigureAwait(true));

        _ = Assert.Single(f.Notifier.Events, static e => e.StartsWith("contacts:", StringComparison.Ordinal));
        Assert.Contains($"contacts:{s_invitee.Value}:{ContactsChangeKind.RoomInvitationUpdated}:{s_invitation.Value}", f.Notifier.Events);
    }

    [Fact]
    public async Task Accept_StoreThrows_PropagatesAndPublishesNothing()
    {
        Fixture f = Fixture.Create(RoomInvitationAcceptResult.NotFound);
        f.Store.Throw = new InvalidOperationException("db down");

        _ = await Assert.ThrowsAsync<InvalidOperationException>(
            () => f.Service.RespondRoomInvitationAsync(f.Context, s_invitation, accept: true)).ConfigureAwait(true);

        f.AssertNoEffects();
    }

    [Fact]
    public async Task Accept_RealtimeGroupThrowsAfterCommit_PropagatesButInvitationAndMembershipArePersisted()
    {
        DateTimeOffset now = new(2026, 12, 18, 3, 0, 0, TimeSpan.Zero);
        FakeTimeProvider time = new(now);
        InMemoryChatStore chat = new(time, new InMemoryIdentityStore());
        chat.SeedRoom(
            new RoomRecord { OrganizationId = s_organization, Id = s_room, Kind = RoomKind.PrivateChannel, Name = "r", MemberCount = 1, CreatedBy = s_inviter, CreatedAt = now },
            new RoomMemberRecord { OrganizationId = s_organization, RoomId = s_room, MemberId = s_inviter, Role = RoomMemberRole.Owner, JoinedAt = now });
        (bool created, RoomInvitationId invitationId) = await chat
            .CreateRoomInvitationAsync(s_organization, RoomInvitationId.NewVersion7(), s_room, s_inviter, s_invitee, now)
            .ConfigureAwait(true);
        Assert.True(created);

        IRealtimeGroupManager groups = Substitute.For<IRealtimeGroupManager>();
        _ = groups.AddMemberToRoomGroupAsync(default, default, default, default).ReturnsForAnyArgs(Task.FromException(new InvalidOperationException("group down")));
        RoomInvitationService service = new(chat, chat, chat, Fixture.ActiveDirectory(), groups, new RecordingNotifier(), time);

        _ = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.RespondRoomInvitationAsync(Fixture.Ctx(), invitationId, accept: true)).ConfigureAwait(true);

        Assert.Empty(await chat.ListPendingRoomInvitationsAsync(s_organization, s_invitee).ConfigureAwait(true));
        Assert.NotNull(await chat.GetRoomMemberAsync(s_organization, s_room, s_invitee).ConfigureAwait(true));
        Assert.Equal(
            OpStatus.NotFound,
            await service.RespondRoomInvitationAsync(Fixture.Ctx(), invitationId, accept: true).ConfigureAwait(true));
    }

    [Fact]
    public async Task Decline_UsesRespondRoomInvitationAsync_NeverAcceptRoomInvitationAsync_NeverTouchesRoomStore()
    {
        Fixture f = Fixture.Create(RoomInvitationAcceptResult.NotFound);
        f.Store.DeclineResult = (true, s_room, s_inviter);

        Assert.Equal(OpStatus.Ok, await f.Service.RespondRoomInvitationAsync(f.Context, s_invitation, accept: false).ConfigureAwait(true));

        Assert.Equal(0, f.Store.AcceptCalls);
        Assert.Equal(1, f.Store.DeclineCalls);
        Assert.Empty(f.Rooms.ReceivedCalls());
        await f.Groups.DidNotReceiveWithAnyArgs().AddMemberToRoomGroupAsync(default, default, default, default).ConfigureAwait(true);
        Assert.Equal(
            [
                $"contacts:{s_invitee.Value}:{ContactsChangeKind.RoomInvitationUpdated}:{s_invitation.Value}",
                $"contacts:{s_inviter.Value}:{ContactsChangeKind.RoomInvitationUpdated}:{s_invitation.Value}",
            ],
            f.Notifier.Events);
    }

    [Fact]
    public async Task Decline_NotUpdated_ReturnsNotFound()
    {
        Fixture f = Fixture.Create(RoomInvitationAcceptResult.NotFound);
        f.Store.DeclineResult = (false, RoomId.Empty, MemberId.Empty);

        Assert.Equal(OpStatus.NotFound, await f.Service.RespondRoomInvitationAsync(f.Context, s_invitation, accept: false).ConfigureAwait(true));

        Assert.Empty(f.Notifier.Events);
    }

    [Fact]
    public async Task Accept_EmptyInvitationId_ReturnsInvalid_NoStoreCall()
    {
        Fixture f = Fixture.Create(RoomInvitationAcceptResult.NotFound);

        Assert.Equal(OpStatus.Invalid, await f.Service.RespondRoomInvitationAsync(f.Context, default, accept: true).ConfigureAwait(true));

        Assert.Equal(0, f.Store.AcceptCalls);
        Assert.Equal(0, f.Store.DeclineCalls);
    }

    [Fact]
    public async Task Accept_DisabledCaller_ReturnsForbidden_NoStoreCall()
    {
        Fixture f = Fixture.Create(RoomInvitationAcceptResult.NotFound, callerStatus: MemberStatus.Disabled);

        Assert.Equal(OpStatus.Forbidden, await f.Service.RespondRoomInvitationAsync(f.Context, s_invitation, accept: true).ConfigureAwait(true));

        Assert.Equal(0, f.Store.AcceptCalls);
        Assert.Equal(0, f.Store.DeclineCalls);
    }

    private sealed class Fixture
    {
        public required RoomInvitationService Service { get; init; }

        public required ScriptedInvitationStore Store { get; init; }

        public required IRoomStore Rooms { get; init; }

        public required IRoomPreferenceStore Preferences { get; init; }

        public required IRealtimeGroupManager Groups { get; init; }

        public required RecordingNotifier Notifier { get; init; }

        public RequestContext Context => Ctx();

        public static RequestContext Ctx()
            => new() { OrganizationId = s_organization, MemberId = s_invitee, Permissions = EffectivePermissionSet.FromDefinitions([]), ConnectionKey = 1 };

        public static RoomInvitationAcceptResult Accepted(bool memberAdded, bool allowHistory, long lastSeq, int metaVer)
            => new()
            {
                Status = RoomInvitationAcceptStatus.Accepted,
                RoomId = s_room,
                InviterId = s_inviter,
                MemberAdded = memberAdded,
                AllowNewMemberHistory = allowHistory,
                RoomLastSeq = lastSeq,
                RoomMetadataVersion = metaVer,
            };

        public static IMemberDirectoryReader ActiveDirectory(MemberStatus status = MemberStatus.Active)
        {
            IMemberDirectoryReader directory = Substitute.For<IMemberDirectoryReader>();
            _ = directory.GetMemberAsync(default, default, default).ReturnsForAnyArgs(Task.FromResult<MemberRecord?>(new MemberRecord
            {
                OrganizationId = s_organization,
                Id = s_invitee,
                DisplayName = "invitee",
                EmailNormalized = "invitee@a.vn",
                Role = OrganizationRole.Member,
                Status = status,
                PasswordHash = "x",
                CreatedAt = DateTimeOffset.UnixEpoch,
            }));
            return directory;
        }

        public static Fixture Create(RoomInvitationAcceptResult result, bool withPreferences = true, MemberStatus callerStatus = MemberStatus.Active)
        {
            ScriptedInvitationStore store = new(result);
            IRoomStore rooms = Substitute.For<IRoomStore>();
            IRoomPreferenceStore preferences = Substitute.For<IRoomPreferenceStore>();
            IRealtimeGroupManager groups = Substitute.For<IRealtimeGroupManager>();
            RecordingNotifier notifier = new();
            RoomInvitationService service = new(
                store,
                rooms,
                Substitute.For<IRoomAccessStore>(),
                ActiveDirectory(callerStatus),
                groups,
                notifier,
                new FakeTimeProvider(new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero)),
                withPreferences ? preferences : null);
            return new Fixture { Service = service, Store = store, Rooms = rooms, Preferences = preferences, Groups = groups, Notifier = notifier };
        }

        public void AssertNoEffects()
        {
            Assert.Empty(this.Notifier.Events);
            Assert.Empty(this.Groups.ReceivedCalls());
            Assert.Empty(this.Rooms.ReceivedCalls());
            Assert.Empty(this.Preferences.ReceivedCalls());
        }
    }

    private sealed class ScriptedInvitationStore(RoomInvitationAcceptResult result) : IRoomInvitationStore
    {
        public Exception? Throw { get; set; }

        public int AcceptCalls { get; private set; }

        public int DeclineCalls { get; private set; }

        public (bool Updated, RoomId RoomId, MemberId InviterId) DeclineResult { get; set; } = (false, RoomId.Empty, MemberId.Empty);

        public Task<RoomInvitationAcceptResult> AcceptRoomInvitationAsync(
            OrganizationId organizationId,
            RoomInvitationId invitationId,
            MemberId inviteeId,
            DateTimeOffset nowUtc,
            CancellationToken ct = default)
        {
            this.AcceptCalls++;
            return this.Throw is not null ? Task.FromException<RoomInvitationAcceptResult>(this.Throw) : Task.FromResult(result);
        }

        public Task<(bool Updated, RoomId RoomId, MemberId InviterId)> RespondRoomInvitationAsync(
            OrganizationId organizationId,
            RoomInvitationId invitationId,
            MemberId inviteeId,
            bool accept,
            DateTimeOffset nowUtc,
            CancellationToken ct = default)
        {
            this.DeclineCalls++;
            return Task.FromResult(this.DeclineResult);
        }

        public Task<IReadOnlyList<RoomInvitationRecord>> ListPendingRoomInvitationsAsync(OrganizationId organizationId, MemberId inviteeId, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<RoomInvitationRecord>>([]);

        public Task<(bool Created, RoomInvitationId InvitationId)> CreateRoomInvitationAsync(
            OrganizationId organizationId,
            RoomInvitationId candidateInvitationId,
            RoomId roomId,
            MemberId inviterId,
            MemberId inviteeId,
            DateTimeOffset nowUtc,
            CancellationToken ct = default)
            => Task.FromResult((false, RoomInvitationId.Empty));
    }

    private sealed class RecordingNotifier : IChatRealtimeNotifier
    {
        public List<string> Events { get; } = [];

        public Task PublishRoomMessageChangedAsync(OrganizationId organizationId, MessageRecord message, RoomTimelineEventKind kind, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishRoomMessageCreatedAsync(OrganizationId organizationId, MessageRecord message, ulong? excludeConnectionKey = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishRoomListChangedAsync(
            OrganizationId organizationId,
            MemberId memberId,
            RoomId roomId,
            RoomListChangeKind changeKind,
            long lastReadSeq = 0,
            int mentionCount = 0,
            int metadataVersion = 0,
            CancellationToken ct = default)
        {
            this.Events.Add($"room:{memberId.Value}:{roomId.Value}:{changeKind}:{metadataVersion}");
            return Task.CompletedTask;
        }

        public Task PublishConversationLabelsChangedAsync(
            OrganizationId organizationId,
            MemberId memberId,
            IReadOnlyList<ConversationLabelRecord> labels,
            ulong? excludeConnectionKey = null,
            CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishContactsChangedAsync(
            OrganizationId organizationId,
            MemberId memberId,
            ContactsChangeKind changeKind,
            Guid subjectId,
            CancellationToken ct = default)
        {
            this.Events.Add($"contacts:{memberId.Value}:{changeKind}:{subjectId}");
            return Task.CompletedTask;
        }
    }
}
