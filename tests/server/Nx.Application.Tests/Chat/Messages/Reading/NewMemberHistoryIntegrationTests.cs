// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Abstractions.Persistence.OrganizationUnits;
using Nx.Abstractions.Persistence.Retention;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat.Rooms;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence.Chat.Rooms;
using Nx.Infrastructure.Persistence.OrganizationUnits;
using Nx.Infrastructure.Persistence.Retention;
using Xunit;

namespace Nx.Application.Tests.Chat.Messages.Reading;

/// <summary>"New members may see history: off" holds for every way into a room, from the first moment a member is in it.</summary>
[Trait("Category", "Integration")]
public sealed class NewMemberHistoryIntegrationTests : IAsyncLifetime
{
    private const int EarlierMessages = 3;

    private SendPathHarness _db = null!;

    public async Task InitializeAsync() => _db = await SendPathHarness.StartAsync().ConfigureAwait(false);

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    public enum Way
    {
        Add,
        JoinPublic,
        AcceptInvitation,
        UnitGroup,
    }

    [Theory]
    [InlineData(Way.Add, false)]
    [InlineData(Way.Add, true)]
    [InlineData(Way.JoinPublic, false)]
    [InlineData(Way.JoinPublic, true)]
    [InlineData(Way.AcceptInvitation, false)]
    [InlineData(Way.AcceptInvitation, true)]
    [InlineData(Way.UnitGroup, false)]
    [InlineData(Way.UnitGroup, true)]
    public async Task NewMember_SyncsEarlierMessagesOnlyWhenTheRoomAllowsIt(Way way, bool allowHistory)
    {
        Scene s = await this.ArrangeAsync(way, allowHistory).ConfigureAwait(true);

        await this.EnterAsync(way, s).ConfigureAwait(true);

        long[] earlier = [.. Enumerable.Range(1, EarlierMessages).Select(static i => (long)i)];
        long[] visibleOnEntry = allowHistory ? earlier : [];
        long[] synced = await this.SyncedSeqsAsync(s).ConfigureAwait(true);
        Assert.Equal(visibleOnEntry, synced);
        RoomSummaryRecord summary = await this.SummaryAsync(s).ConfigureAwait(true);
        Assert.Equal(allowHistory ? EarlierMessages : 0, summary.UnreadCountCapped);
        Assert.Equal(allowHistory ? EarlierMessages : 0, summary.LastMessageSeq);
        Assert.Equal(allowHistory ? "hello" : string.Empty, summary.LastMessagePreview);

        await this.SendAsync(s).ConfigureAwait(true);

        long later = EarlierMessages + 1;
        long[] visibleAfterSend = [.. visibleOnEntry, later];
        synced = await this.SyncedSeqsAsync(s).ConfigureAwait(true);
        Assert.Equal(visibleAfterSend, synced);
    }

    /// <summary>A clear for everybody holds for whoever comes later, although the room shows its history to new members.</summary>
    [Theory]
    [InlineData(Way.Add)]
    [InlineData(Way.JoinPublic)]
    [InlineData(Way.AcceptInvitation)]
    [InlineData(Way.UnitGroup)]
    public async Task NewMember_AfterAClearForEveryone_ReadsNothingBelowIt(Way way)
    {
        Scene s = await this.ArrangeAsync(way, allowHistory: true).ConfigureAwait(true);
        ClearedForEveryone cleared = await _db.Moderation
            .ClearHistoryForEveryoneAsync(s.Organization, s.Room, s.Owner, OrganizationRole.Owner, EarlierMessages, _db.Now).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, cleared.Status);

        await this.EnterAsync(way, s).ConfigureAwait(true);

        long[] synced = await this.SyncedSeqsAsync(s).ConfigureAwait(true);
        Assert.Equal([EarlierMessages + 1L], synced);
    }

    [Theory]
    [InlineData(Way.Add)]
    [InlineData(Way.UnitGroup)]
    public async Task RepeatedEntry_KeepsTheExistingMembersClearedPosition(Way way)
    {
        Scene s = await this.ArrangeAsync(way, allowHistory: false).ConfigureAwait(true);
        await this.EnterAsync(way, s).ConfigureAwait(true);
        await this.SendAsync(s).ConfigureAwait(true);

        await this.EnterAsync(way, s).ConfigureAwait(true);

        Assert.Equal(EarlierMessages, await this.ClearedAsync(s, s.Newcomer).ConfigureAwait(true));
        Assert.Equal(0L, await this.ClearedAsync(s, s.Owner).ConfigureAwait(true));
        long[] synced = await this.SyncedSeqsAsync(s).ConfigureAwait(true);
        Assert.Equal([EarlierMessages + 1L], synced);
    }

    /// <summary>The message commits after the service has read the room and before the member row is written.</summary>
    [Fact]
    public async Task AddRoomMembers_MessageCommittedWhileAdding_IsHidden_AndTheNextOneIsVisible()
    {
        Scene s = await this.ArrangeAsync(Way.Add, allowHistory: false).ConfigureAwait(true);
        IRoomAccessStore access = Substitute.For<IRoomAccessStore>();
        _ = access.GetRoomActorAsync(default, default, default, default).ReturnsForAnyArgs(async call =>
        {
            RoomActorRead read = await _db.RoomAccess
                .GetRoomActorAsync(call.ArgAt<OrganizationId>(0), call.ArgAt<RoomId>(1), call.ArgAt<MemberId>(2), call.ArgAt<CancellationToken>(3))
                .ConfigureAwait(false);
            await this.SendAsync(s).ConfigureAwait(false);
            return read;
        });

        Assert.Equal(OpStatus.Ok, await this.Membership(access).AddRoomMembersAsync(_db.Context(s.Organization, s.Owner), s.Room, [s.Newcomer]).ConfigureAwait(true));

        Assert.Empty(await this.SyncedSeqsAsync(s).ConfigureAwait(true));
        await this.SendAsync(s).ConfigureAwait(true);
        long[] synced = await this.SyncedSeqsAsync(s).ConfigureAwait(true);
        Assert.Equal([EarlierMessages + 2L], synced);
    }

    [Fact]
    public async Task UnitGroup_NewcomerWithHistoryOff_DoesNotHoldBackTheClearedHistoryPurge()
    {
        Scene s = await this.ArrangeAsync(Way.UnitGroup, allowHistory: false).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE room_member SET cleared_before_seq = 2 WHERE room_id = '{s.Room.Value}'").ConfigureAwait(true);

        await this.EnterAsync(Way.UnitGroup, s).ConfigureAwait(true);

        PostgresRetentionStore retention = new(_db.Runtime);
        ClearedHistoryRoom room = Assert.Single(await retention.ListClearedHistoryRoomsAsync(s.Organization, 10).ConfigureAwait(true));
        Assert.Equal(s.Room, room.RoomId);
        Assert.Equal(2L, room.ErasableUpToSeq);
    }

    private async Task<Scene> ArrangeAsync(Way way, bool allowHistory)
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("nmh", 2).ConfigureAwait(false);
        (MemberId owner, MemberId newcomer) = (members[0], members[1]);

        RoomId room;
        Guid unitId = Guid.Empty;
        if (way == Way.UnitGroup)
        {
            PostgresOrganizationUnitStore units = new(_db.Runtime);
            OrganizationUnitMutationOutcome unit = await units.CreateUnitAsync(organization, owner, OrganizationUnitKind.Class, "10A1", _db.Now).ConfigureAwait(false);
            (room, unitId) = (unit.RoomId, unit.UnitId);
            _ = await units.ChangeUnitMembersAsync(organization, owner, unitId, [owner], [], _db.Now).ConfigureAwait(false);
        }
        else
        {
            RoomKind kind = way == Way.JoinPublic ? RoomKind.PublicChannel : RoomKind.PrivateChannel;
            room = await _db.CreateChannelAsync(organization, kind, owner, [owner]).ConfigureAwait(false);
        }

        await _db.ExecAdminAsync($"UPDATE room SET allow_new_member_history = {(allowHistory ? "true" : "false")} WHERE id = '{room.Value}'").ConfigureAwait(false);
        Scene scene = new(organization, room, unitId, owner, newcomer);
        for (int i = 0; i < EarlierMessages; i++)
        {
            await this.SendAsync(scene).ConfigureAwait(false);
        }

        return scene;
    }

    private async Task EnterAsync(Way way, Scene s)
    {
        switch (way)
        {
            case Way.Add:
                Assert.Equal(OpStatus.Ok, await this.Membership(_db.RoomAccess).AddRoomMembersAsync(_db.Context(s.Organization, s.Owner), s.Room, [s.Newcomer]).ConfigureAwait(false));
                break;
            case Way.JoinPublic:
                Assert.Equal(OpStatus.Ok, await this.Membership(_db.RoomAccess).JoinPublicChannelAsync(_db.Context(s.Organization, s.Newcomer), s.Room).ConfigureAwait(false));
                break;
            case Way.AcceptInvitation:
                Guid invitation = Guid.CreateVersion7();
                await _db.ExecAdminAsync(
                    "INSERT INTO room_invitation (organization_id, id, room_id, inviter_id, invitee_id, status, created_at, updated_at) " +
                    $"VALUES ('{s.Organization.Value}', '{invitation}', '{s.Room.Value}', '{s.Owner.Value}', '{s.Newcomer.Value}', {(short)RoomInvitationStatus.Pending}, now(), now())").ConfigureAwait(false);
                RoomInvitationService invitations = new(
                    new PostgresRoomInvitationStore(_db.Runtime),
                    _db.Rooms,
                    _db.RoomAccess,
                    _db.Identity.Members,
                    Substitute.For<IConnectionGroupMembership>(),
                    Substitute.For<IChatRealtimeNotifier>(),
                    new FakeTimeProvider(_db.Now));
                Assert.Equal(OpStatus.Ok, await invitations.RespondRoomInvitationAsync(_db.Context(s.Organization, s.Newcomer), new RoomInvitationId(invitation), accept: true).ConfigureAwait(false));
                break;
            case Way.UnitGroup:
            default:
                PostgresOrganizationUnitStore units = new(_db.Runtime);
                _ = await units.ChangeUnitMembersAsync(s.Organization, s.Owner, s.UnitId, [s.Owner, s.Newcomer], [], _db.Now).ConfigureAwait(false);
                break;
        }
    }

    private RoomMembershipService Membership(IRoomAccessStore access)
        => new(
            _db.Rooms,
            access,
            _db.Identity.Members,
            Substitute.For<IConnectionGroupMembership>(),
            Substitute.For<IChatRealtimeNotifier>(),
            new FakeTimeProvider(_db.Now));

    private async Task SendAsync(Scene s)
    {
        ChatStoreAppendResult sent = await _db.Timeline.AppendMessageAsync(s.Organization, _db.Request(s.Room, s.Owner)).ConfigureAwait(false);
        Assert.Equal(ChatStoreAppendStatus.Appended, sent.Status);
    }

    private async Task<long[]> SyncedSeqsAsync(Scene s)
    {
        (_, IReadOnlyList<MessageRecord> messages) = await _db.Timeline.SyncRoomDeltaAsync(s.Organization, s.Room, s.Newcomer, 0, 100).ConfigureAwait(false);
        return [.. messages.Select(static m => m.RoomSeq)];
    }

    private async Task<RoomSummaryRecord> SummaryAsync(Scene s)
        => Assert.Single(await _db.Timeline.SyncRoomsAsync(s.Organization, s.Newcomer).ConfigureAwait(false), r => r.RoomId == s.Room);

    private Task<long> ClearedAsync(Scene s, MemberId member)
        => _db.AdminScalarAsync<long>("SELECT cleared_before_seq FROM room_member WHERE room_id = $1 AND member_id = $2", s.Room.Value, member.Value);

    private sealed record Scene(OrganizationId Organization, RoomId Room, Guid UnitId, MemberId Owner, MemberId Newcomer);
}
