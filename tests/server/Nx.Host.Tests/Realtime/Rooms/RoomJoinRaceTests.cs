// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Abstractions.Persistence.OrganizationUnits;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat.Messages;
using Nx.Application.Chat.Rooms;
using Nx.Application.Identity.Organizations;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Abstractions.Persistence.Identity;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Realtime;
using NSubstitute;
using Nx.Server.TestDoubles.Chat;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Host.Tests.Realtime.Rooms;

/// <summary>
/// A join made from a membership that was read, or written, before a removal committed. The timeline is sent to whoever is
/// in the room group, so the group is what decides who receives.
/// </summary>
public sealed class RoomJoinRaceTests : IDisposable
{
    private readonly RealtimeTestKit _kit = new();
    private readonly OrganizationId _organization = RealtimeIds.NewOrganization();
    private readonly MemberId _owner = RealtimeIds.NewMember();
    private readonly MemberId _member = RealtimeIds.NewMember();
    private readonly IMemberDirectoryReader _directory = Substitute.For<IMemberDirectoryReader>();
    private readonly InMemoryChatStore _chat;
    private readonly ConnectionGroupMembership _groups;
    private readonly TestConnection _connection;
    private readonly IRoomStore _rooms = Substitute.For<IRoomStore>();
    private readonly TaskCompletionSource _readDone = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _returnRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _holdNextRead;
    private int _idReads;
    private Exception? _idReadError;
    private Func<Task>? _duringIdRead;

    public RoomJoinRaceTests()
    {
        _ = _directory.GetMemberAsync(Arg.Any<OrganizationId>(), Arg.Any<MemberId>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<MemberRecord?>(new MemberRecord
            {
                OrganizationId = call.ArgAt<OrganizationId>(0),
                Id = call.ArgAt<MemberId>(1),
                DisplayName = "Member",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
            }));
        _ = _directory.GetMemberStatusesAsync(Arg.Any<OrganizationId>(), Arg.Any<IReadOnlyList<MemberId>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyDictionary<MemberId, MemberStatus>>(
                call.ArgAt<IReadOnlyList<MemberId>>(1).ToDictionary(id => id, _ => MemberStatus.Active)));
        _chat = new InMemoryChatStore(TimeProvider.System, _directory, Substitute.For<IOrganizationStore>());
        _groups = new ConnectionGroupMembership(_kit.Hub, _kit.Groups, _kit.Registry);
        _connection = _kit.Connect(_organization, _member);

        _ = _rooms.ListActiveMemberRoomIdsAsync(Arg.Any<OrganizationId>(), Arg.Any<MemberId>(), Arg.Any<CancellationToken>())
            .Returns(call => this.HeldAsync(
                async () =>
                {
                    _idReads++;
                    if (_duringIdRead is { } during)
                    {
                        await during().ConfigureAwait(false);
                    }

                    return _idReadError is null
                        ? await _chat.ListActiveMemberRoomIdsAsync(call.ArgAt<OrganizationId>(0), call.ArgAt<MemberId>(1)).ConfigureAwait(false)
                        : throw _idReadError;
                }));
    }

    public void Dispose() => _kit.Registry.Dispose();

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task RemovedBetweenTheReadAndItsReturn_IsNotInTheRoomGroup(bool sync, bool leaves)
    {
        RoomId kept = this.SeedRoom(_owner, _member);
        RoomId lost = this.SeedRoom(_owner, _member);

        Task join = this.StartHeldJoin(sync);
        await _readDone.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        await (leaves ? this.LeaveAsync(lost) : this.KickAsync(lost)).ConfigureAwait(true);
        _returnRead.SetResult();
        await join.ConfigureAwait(true);

        Assert.False(this.InGroup(lost));
        Assert.True(this.InGroup(kept));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AddedBetweenTheReadAndItsReturn_IsInTheRoomGroup(bool sync)
    {
        RoomId kept = this.SeedRoom(_owner, _member);
        RoomId added = this.SeedRoom(_owner);

        Task join = this.StartHeldJoin(sync);
        await _readDone.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await this.Membership(_groups).AddRoomMembersAsync(this.Context(_owner), added, [_member]).ConfigureAwait(true));
        _returnRead.SetResult();
        await join.ConfigureAwait(true);

        Assert.True(this.InGroup(added));
        Assert.True(this.InGroup(kept));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RemovedAndAddedAgainMeanwhile_IsInTheRoomGroup(bool sync)
    {
        RoomId room = this.SeedRoom(_owner, _member);

        Task join = this.StartHeldJoin(sync);
        await _readDone.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        await this.KickAsync(room).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await this.Membership(_groups).AddRoomMembersAsync(this.Context(_owner), room, [_member]).ConfigureAwait(true));
        _returnRead.SetResult();
        await join.ConfigureAwait(true);

        Assert.True(this.InGroup(room));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NoRemovalMeanwhile_ReadsNoIdsASecondTime(bool sync)
    {
        _ = this.SeedRoom(_owner, _member);

        if (sync)
        {
            _ = await this.Sync().SyncRoomsAsync(this.Context(_member)).ConfigureAwait(true);
            Assert.Equal(0, _idReads);
        }
        else
        {
            await new ConnectionRoomBinder(_rooms, _groups).BindConnectionRoomsAsync(this.Context(_member)).ConfigureAwait(true);
            Assert.Equal(1, _idReads);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CheckThatFailsOrIsCancelled_LeavesTheRemovedRoomOut(bool cancelled)
    {
        RoomId lost = this.SeedRoom(_owner, _member);

        Task join = this.StartHeldJoin(sync: false);
        await _readDone.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        await this.KickAsync(lost).ConfigureAwait(true);
        _idReadError = cancelled ? new OperationCanceledException() : new InvalidOperationException("read failed");
        _returnRead.SetResult();

        _ = await Assert.ThrowsAnyAsync<Exception>(() => join).ConfigureAwait(true);
        Assert.False(this.InGroup(lost));
    }

    [Fact]
    public async Task JoinThatFailsHalfway_LeavesTheRemovedRoomOut()
    {
        RoomId first = this.SeedRoom(_owner, _member);
        RoomId second = this.SeedRoom(_owner, _member);

        Task join = this.StartHeldJoin(sync: false);
        await _readDone.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        await this.KickAsync(first).ConfigureAwait(true);
        await this.KickAsync(second).ConfigureAwait(true);
        int adds = 0;
        _kit.Groups.BeforeAdd = _ => ++adds == 2 ? Task.FromException(new InvalidOperationException("add failed")) : Task.CompletedTask;
        _returnRead.SetResult();

        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => join).ConfigureAwait(true);
        Assert.False(this.InGroup(first));
        Assert.False(this.InGroup(second));
    }

    [Theory]
    [InlineData("add")]
    [InlineData("join")]
    [InlineData("invitation")]
    [InlineData("unit")]
    public async Task RemovedRightAfterBeingAdded_IsNotInTheRoomGroup(string path)
    {
        IConnectionGroupMembership racing = Substitute.For<IConnectionGroupMembership>();
        _ = racing.WatchMemberRooms(Arg.Any<OrganizationId>(), Arg.Any<MemberId>())
            .Returns(call => _groups.WatchMemberRooms(call.ArgAt<OrganizationId>(0), call.ArgAt<MemberId>(1)));

        RoomId room = RoomId.Empty;

        // The removal commits and runs after the add committed, before the add joins the group.
        _ = racing.AddMemberToRoomGroupAsync(Arg.Any<OrganizationId>(), Arg.Any<MemberId>(), Arg.Any<RoomId>(), Arg.Any<CancellationToken>())
            .Returns(async _ =>
            {
                Assert.True((await _chat.RemoveRoomMemberAsync(_organization, room, _member).ConfigureAwait(true)).Removed);
                await _groups.RemoveMemberFromRoomGroupAsync(_organization, _member, room).ConfigureAwait(true);
                await _groups.AddMemberToRoomGroupAsync(_organization, _member, room).ConfigureAwait(true);
            });

        switch (path)
        {
            case "add":
                room = this.SeedRoom(_owner);
                Assert.Equal(OpStatus.Ok, await this.Membership(racing).AddRoomMembersAsync(this.Context(_owner), room, [_member]).ConfigureAwait(true));
                break;
            case "join":
                room = this.SeedRoom(RoomKind.PublicChannel, _owner);
                Assert.Equal(OpStatus.Ok, await this.Membership(racing).JoinPublicChannelAsync(this.Context(_member), room).ConfigureAwait(true));
                break;
            case "invitation":
                room = this.SeedRoom(_owner);
                RoomInvitationId invitation = RoomInvitationId.NewVersion7();
                _ = await _chat.CreateRoomInvitationAsync(_organization, invitation, room, _owner, _member, DateTimeOffset.UtcNow).ConfigureAwait(true);
                RoomInvitationService invitations = new(_chat, _rooms, _chat, _directory, racing, Substitute.For<IChatRealtimeNotifier>(), TimeProvider.System);
                Assert.Equal(OpStatus.Ok, await invitations.RespondRoomInvitationAsync(this.Context(_member), invitation, accept: true).ConfigureAwait(true));
                break;
            default:
                InMemoryOrganizationUnitStore units = new(_chat, _directory);
                OrganizationUnitMutationOutcome unit = await units.CreateUnitAsync(_organization, _owner, OrganizationUnitKind.Team, "Team", DateTimeOffset.UtcNow).ConfigureAwait(true);
                room = unit.RoomId;
                OrganizationUnitService service = new(units, Substitute.For<IChatRealtimeNotifier>(), racing, TimeProvider.System, NullLogger.Instance, _rooms);
                Assert.Equal(OpStatus.Ok, (await service.ChangeUnitMembersAsync(this.Context(_owner), unit.UnitId, [_member], []).ConfigureAwait(true)).Status);
                break;
        }

        Assert.False(this.InGroup(room));
    }

    [Fact]
    public async Task RemovalOfACancelledRequest_StillLeavesTheGroup()
    {
        RoomId room = this.SeedRoom(_owner, _member);
        await _groups.AddMemberToRoomGroupAsync(_organization, _member, room).ConfigureAwait(true);

        await _groups.RemoveMemberFromRoomGroupAsync(_organization, _member, room, new CancellationToken(canceled: true)).ConfigureAwait(true);

        Assert.False(this.InGroup(room));
    }

    [Fact]
    public async Task DeletedRoomWhoseRequestIsCancelledWhileNotifying_TakesEveryMemberOut()
    {
        RoomId room = this.SeedRoom(_owner, _member);
        TestConnection ownerConnection = _kit.Connect(_organization, _owner);
        await _groups.AddMemberToRoomGroupAsync(_organization, _owner, room).ConfigureAwait(true);
        await _groups.AddMemberToRoomGroupAsync(_organization, _member, room).ConfigureAwait(true);
        using CancellationTokenSource request = new();
        IChatRealtimeNotifier notifier = Substitute.For<IChatRealtimeNotifier>();
        _ = notifier.PublishRoomListChangedAsync(default, default, default, default, ct: default)
            .ReturnsForAnyArgs(async call =>
            {
                await request.CancelAsync().ConfigureAwait(false);
                call.ArgAt<CancellationToken>(6).ThrowIfCancellationRequested();
            });
        RoomModerationService moderation = new(_chat, _chat, _chat, _groups, notifier, TimeProvider.System, new InMemoryStorageObjectStore());

        Assert.Equal(OpStatus.Ok, await moderation.DeleteRoomAsync(this.Context(_owner), room, request.Token).ConfigureAwait(true));

        Assert.Empty(_kit.Groups.GetGroupMembers(RealtimeIds.Room(_organization, room)));
        Assert.NotEqual(_connection.Id, ownerConnection.Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RejoinThatStopsHalfway_LeavesARoomRemovedAfterTheRead(bool cancelled)
    {
        RoomId first = this.SeedRoom(_owner, _member);
        RoomId second = this.SeedRoom(_owner, _member);

        Task join = this.StartHeldJoin(sync: false);
        await _readDone.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        // Recorded as removals, while the member still belongs: the check reads both and rejoins them.
        await _groups.RemoveMemberFromRoomGroupAsync(_organization, _member, first).ConfigureAwait(true);
        await _groups.RemoveMemberFromRoomGroupAsync(_organization, _member, second).ConfigureAwait(true);
        List<RoomId> rejoined = [];
        bool settling = false;
        _duringIdRead = () =>
        {
            settling = true;
            return Task.CompletedTask;
        };
        _kit.Groups.BeforeAdd = async group =>
        {
            if (!settling)
            {
                return;
            }

            if (rejoined.Count == 0)
            {
                // Removed before this first rejoin takes effect: the list it is made from is now stale.
                rejoined.Add(group == RealtimeIds.Room(_organization, first) ? first : second);
                await this.KickAsync(rejoined[0]).ConfigureAwait(false);
                return;
            }

            settling = false;
            throw cancelled ? new OperationCanceledException() : new InvalidOperationException("add failed");
        };
        _returnRead.SetResult();

        _ = await Assert.ThrowsAnyAsync<Exception>(() => join).ConfigureAwait(true);
        _ = Assert.Single(rejoined);
        Assert.False(this.InGroup(first));
        Assert.False(this.InGroup(second));
    }

    [Fact]
    public async Task RemovalsThatKeepComing_StopRejoiningAndLeaveTheRoomOut()
    {
        RoomId room = this.SeedRoom(_owner, _member);
        _duringIdRead = () => _idReads <= 10
            ? _groups.RemoveMemberFromRoomGroupAsync(_organization, _member, room)
            : Task.CompletedTask;

        await new ConnectionRoomBinder(_rooms, _groups).BindConnectionRoomsAsync(this.Context(_member)).ConfigureAwait(true);

        // The sign-in read and three checks.
        Assert.Equal(4, _idReads);
        Assert.False(this.InGroup(room));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task FinishedJoin_LeavesNoWatchOpen(bool sync, bool fails)
    {
        RoomId room = this.SeedRoom(_owner, _member);
        List<IRoomGroupWatch> watches = [];
        IConnectionGroupMembership groups = this.ForwardingGroups(watches);
        _ = groups.JoinRoomGroupsAsync(default, default, default!, default)
            .ReturnsForAnyArgs(_ => fails ? Task.FromException(new InvalidOperationException("join failed")) : Task.CompletedTask);

        Task join = sync
            ? this.Sync(groups).SyncRoomsAsync(this.Context(_member))
            : new ConnectionRoomBinder(_rooms, groups).BindConnectionRoomsAsync(this.Context(_member));
        if (fails)
        {
            _ = await Assert.ThrowsAsync<InvalidOperationException>(() => join).ConfigureAwait(true);
        }
        else
        {
            await join.ConfigureAwait(true);
        }

        // A watch still registered would record this removal and ask for the ids.
        await _groups.RemoveMemberFromRoomGroupAsync(_organization, _member, room).ConfigureAwait(true);
        bool read = false;
        await Assert.Single(watches).SettleAsync(_ =>
        {
            read = true;
            return Task.FromResult<IReadOnlyList<RoomId>>([]);
        }).ConfigureAwait(true);
        Assert.False(read);
    }

    [Theory]
    [InlineData("add")]
    [InlineData("removal notification")]
    public async Task UnitReconcileCancelledAfterTheCommit_TakesEveryRemovedMemberOut(string cancelledAt)
    {
        MemberId other = RealtimeIds.NewMember();
        MemberId[] joining = [RealtimeIds.NewMember(), RealtimeIds.NewMember()];
        TestConnection otherConnection = _kit.Connect(_organization, other);
        TestConnection[] joiningConnections = [.. joining.Select(member => _kit.Connect(_organization, member))];
        using CancellationTokenSource request = new();
        List<(MemberId Member, RoomListChangeKind Kind)> heard = [];
        bool cancelAtJoin = false;
        IConnectionGroupMembership groups = this.ForwardingGroups([]);
        _ = groups.RemoveMemberFromRoomGroupAsync(default, default, default, default)
            .ReturnsForAnyArgs(call => _groups.RemoveMemberFromRoomGroupAsync(
                call.ArgAt<OrganizationId>(0), call.ArgAt<MemberId>(1), call.ArgAt<RoomId>(2), call.ArgAt<CancellationToken>(3)));
        _ = groups.AddMemberToRoomGroupAsync(default, default, default, default)
            .ReturnsForAnyArgs(async call =>
            {
                if (cancelAtJoin)
                {
                    await request.CancelAsync().ConfigureAwait(false);
                }

                call.ArgAt<CancellationToken>(3).ThrowIfCancellationRequested();
                await _groups.AddMemberToRoomGroupAsync(
                    call.ArgAt<OrganizationId>(0), call.ArgAt<MemberId>(1), call.ArgAt<RoomId>(2), call.ArgAt<CancellationToken>(3)).ConfigureAwait(false);
            });
        (OrganizationUnitService service, Guid unitId, RoomId room) = await this.SeedUnitAsync(groups, request, cancelledAt == "removal notification", heard).ConfigureAwait(true);
        _ = await service.ChangeUnitMembersAsync(this.Context(_owner), unitId, [_member, other], []).ConfigureAwait(true);
        await _groups.AddMemberToRoomGroupAsync(_organization, _member, room).ConfigureAwait(true);
        await _groups.AddMemberToRoomGroupAsync(_organization, other, room).ConfigureAwait(true);

        cancelAtJoin = cancelledAt == "add";
        (OpStatus status, _, _) = await service.ChangeUnitMembersAsync(this.Context(_owner), unitId, joining, [_member, other], request.Token).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.True(request.IsCancellationRequested);
        Assert.False(this.InGroup(room));
        Assert.DoesNotContain(_kit.Groups.GetGroupMembers(RealtimeIds.Room(_organization, room)), c => c.ConnectionId == otherConnection.Id);
        foreach (TestConnection connection in joiningConnections)
        {
            Assert.Contains(_kit.Groups.GetGroupMembers(RealtimeIds.Room(_organization, room)), c => c.ConnectionId == connection.Id);
        }

        Assert.All(joining, member => Assert.Contains((member, RoomListChangeKind.Joined), heard));
    }

    [Fact]
    public async Task UnitDeleteCancelledWhileNotifying_TakesEveryMemberOut()
    {
        MemberId other = RealtimeIds.NewMember();
        TestConnection otherConnection = _kit.Connect(_organization, other);
        using CancellationTokenSource request = new();
        (OrganizationUnitService service, Guid unitId, RoomId room) = await this.SeedUnitAsync(_groups, request, cancelOnRemoval: true).ConfigureAwait(true);
        _ = await service.ChangeUnitMembersAsync(this.Context(_owner), unitId, [_member, other], []).ConfigureAwait(true);
        Assert.True(this.InGroup(room));

        Assert.Equal(OpStatus.Ok, await service.DeleteUnitAsync(this.Context(_owner), unitId, request.Token).ConfigureAwait(true));

        Assert.True(request.IsCancellationRequested);
        Assert.False(this.InGroup(room));
        Assert.DoesNotContain(_kit.Groups.GetGroupMembers(RealtimeIds.Room(_organization, room)), c => c.ConnectionId == otherConnection.Id);
    }

    // A unit whose notifier, when asked to, cancels the request on the first removal it announces.
    private async Task<(OrganizationUnitService Service, Guid UnitId, RoomId RoomId)> SeedUnitAsync(
        IConnectionGroupMembership groups,
        CancellationTokenSource request,
        bool cancelOnRemoval,
        List<(MemberId Member, RoomListChangeKind Kind)>? heard = null)
    {
        IChatRealtimeNotifier notifier = Substitute.For<IChatRealtimeNotifier>();
        _ = notifier.PublishRoomListChangedAsync(default, default, default, default, ct: default)
            .ReturnsForAnyArgs(async call =>
            {
                if (cancelOnRemoval && call.ArgAt<RoomListChangeKind>(3) != RoomListChangeKind.Joined)
                {
                    await request.CancelAsync().ConfigureAwait(false);
                }

                call.ArgAt<CancellationToken>(6).ThrowIfCancellationRequested();
                heard?.Add((call.ArgAt<MemberId>(1), call.ArgAt<RoomListChangeKind>(3)));
            });
        InMemoryOrganizationUnitStore units = new(_chat, _directory);
        OrganizationUnitMutationOutcome unit = await units
            .CreateUnitAsync(_organization, _owner, OrganizationUnitKind.Team, "Team", DateTimeOffset.UtcNow)
            .ConfigureAwait(false);
        return (new OrganizationUnitService(units, notifier, groups, TimeProvider.System, NullLogger.Instance, _rooms), unit.UnitId, unit.RoomId);
    }

    // The real watches behind a double whose joins and removals a test decides.
    private IConnectionGroupMembership ForwardingGroups(List<IRoomGroupWatch> watches)
    {
        IConnectionGroupMembership groups = Substitute.For<IConnectionGroupMembership>();
        _ = groups.WatchMemberRooms(Arg.Any<OrganizationId>(), Arg.Any<MemberId>())
            .Returns(call =>
            {
                IRoomGroupWatch watch = _groups.WatchMemberRooms(call.ArgAt<OrganizationId>(0), call.ArgAt<MemberId>(1));
                watches.Add(watch);
                return watch;
            });
        return groups;
    }

    private async Task<IReadOnlyList<RoomId>> HeldAsync(Func<Task<IReadOnlyList<RoomId>>> read)
    {
        IReadOnlyList<RoomId> result = await read().ConfigureAwait(false);
        await this.HoldAsync().ConfigureAwait(false);
        return result;
    }

    private async Task HoldAsync()
    {
        if (_holdNextRead)
        {
            _holdNextRead = false;
            _readDone.SetResult();
            await _returnRead.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        }
    }

    private Task StartHeldJoin(bool sync)
    {
        _holdNextRead = true;
        return sync
            ? this.Sync().SyncRoomsAsync(this.Context(_member))
            : new ConnectionRoomBinder(_rooms, _groups).BindConnectionRoomsAsync(this.Context(_member));
    }

    private RoomSyncService Sync(IConnectionGroupMembership? groups = null)
    {
        IRoomTimelineStore timeline = Substitute.For<IRoomTimelineStore>();
        _ = timeline.SyncRoomsAsync(Arg.Any<OrganizationId>(), Arg.Any<MemberId>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                IReadOnlyList<RoomSummaryRecord> result = await _chat
                    .SyncRoomsAsync(call.ArgAt<OrganizationId>(0), call.ArgAt<MemberId>(1))
                    .ConfigureAwait(false);
                await this.HoldAsync().ConfigureAwait(false);
                return result;
            });
        return new RoomSyncService(_chat, timeline, _directory, groups ?? _groups, TimeProvider.System, _rooms);
    }

    private RoomMembershipService Membership(IConnectionGroupMembership groups)
        => new(_chat, _chat, _directory, groups, Substitute.For<IChatRealtimeNotifier>(), TimeProvider.System);

    private async Task KickAsync(RoomId room)
    {
        RoomModerationService moderation = new(_chat, _chat, _chat, _groups, Substitute.For<IChatRealtimeNotifier>(), TimeProvider.System, new InMemoryStorageObjectStore());
        Assert.Equal(OpStatus.Ok, await moderation.RemoveRoomMemberAsync(this.Context(_owner), room, _member).ConfigureAwait(true));
    }

    private async Task LeaveAsync(RoomId room)
        => Assert.Equal(OpStatus.Ok, await this.Membership(_groups).LeaveRoomAsync(this.Context(_member), room).ConfigureAwait(true));

    private bool InGroup(RoomId room)
        => _kit.Groups.GetGroupMembers(RealtimeIds.Room(_organization, room))
            .Any(c => c.ConnectionId == _connection.Id);

    private RoomId SeedRoom(params MemberId[] members) => this.SeedRoom(RoomKind.PrivateChannel, members);

    private RoomId SeedRoom(RoomKind kind, params MemberId[] members)
    {
        RoomId room = RoomId.NewVersion7();
        _chat.SeedRoom(
            new RoomRecord
            {
                OrganizationId = _organization,
                Id = room,
                Kind = kind,
                Name = "room-" + room.Value.ToString("N"),
                MetadataVersion = 1,
                MemberCount = members.Length,
                CreatedBy = _owner,
                CreatedAt = DateTimeOffset.UtcNow,
            },
            [.. members.Select(id => new RoomMemberRecord
            {
                OrganizationId = _organization,
                RoomId = room,
                MemberId = id,
                Role = id == _owner ? RoomMemberRole.Owner : RoomMemberRole.Member,
                JoinedAt = DateTimeOffset.UtcNow,
            })]);
        return room;
    }

    private RequestContext Context(MemberId member)
        => new(
            _organization,
            member,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            member == _owner ? OrganizationRole.Admin : OrganizationRole.Member,
            OrganizationCapabilities.None,
            RealtimeTestKit.Permissions(_organization, "*", Permissions.OrganizationUnitManage),
            0,
            member == _member ? _connection.Id : 0,
            CancellationToken.None);
}
