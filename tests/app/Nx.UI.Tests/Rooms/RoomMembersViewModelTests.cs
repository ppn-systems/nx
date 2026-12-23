// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace.Rooms;
using Xunit;

namespace Nx.UI.Tests.Rooms;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class RoomMembersViewModelTests
{
    private static readonly Guid s_roomId = Guid.Parse("01930000-0000-7000-8000-00000000d7a1");
    private static readonly Guid s_me = Guid.Parse("01930000-0000-7000-8000-00000000d7b1");
    private static readonly Guid s_owner = Guid.Parse("01930000-0000-7000-8000-00000000d7b2");
    private static readonly Guid s_other = Guid.Parse("01930000-0000-7000-8000-00000000d7b3");
    private static readonly Guid s_avatar = Guid.Parse("01930000-0000-7000-8000-00000000d7c1");

    private sealed class Harness
    {
        public IWorkspaceSession Session { get; } = Substitute.For<IWorkspaceSession>();

        public FakeActiveRoomContext Context { get; } = new();

        public LocalizationService Loc { get; } = new();

        public bool ShowSelfOnline { get; set; } = true;

        public bool CanManage { get; set; } = true;

        public byte[]? CachedAvatar { get; set; }

        public List<Guid> AvatarRequests { get; } = [];

        public List<Action<byte[]>> AvatarCallbacks { get; } = [];

        public List<IReadOnlyList<ConversationMemberItem>> Stored { get; } = [];

        public RoomMembersViewModel Vm { get; }

        public Harness(bool withRoom = true)
        {
            if (withRoom)
            {
                this.Context.ActiveRoomId = s_roomId;
            }

            this.Vm = new RoomMembersViewModel(
                this.Session,
                this.Loc,
                this.Context,
                () => s_me,
                () => this.ShowSelfOnline,
                () => this.CanManage,
                _ => Task.CompletedTask,
                _ => this.CachedAvatar,
                (id, cb) =>
                {
                    this.AvatarRequests.Add(id);
                    this.AvatarCallbacks.Add(cb);
                },
                this.Stored.Add);
        }

        public void ReplyMembers(params ConversationMemberItem[] members)
            => _ = this.Session.LoadMembersAsync(s_roomId, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>(members));
    }

    private static ConversationMemberItem Member(Guid id, string name, RoomMemberRole role, bool online = true, Guid avatar = default)
        => new() { MemberId = id, DisplayName = name, Role = role, IsOnline = online, AvatarObjectId = avatar };

    [Fact]
    public void ShowCount_UsesTheLargerOfRoomAndLoadedMemberCount()
    {
        Harness h = new();

        h.Vm.ShowCount(10, 3);
        string larger = h.Vm.CountText;
        h.Vm.ShowCount(2, 7);

        Assert.Equal(h.Loc.FormatMemberCount(10), larger);
        Assert.Equal(h.Loc.FormatMemberCount(7), h.Vm.CountText);
    }

    [Fact]
    public void Rebuild_MapsRoleBadgesAndSelfRow()
    {
        Harness h = new();

        h.Vm.ShowRows(
            h.Context.ActiveRoomId,
            [Member(s_owner, "Owner", RoomMemberRole.Owner), Member(s_me, "Me", RoomMemberRole.Moderator), Member(s_other, "Other", RoomMemberRole.Member)],
            callerIsAdmin: true);

        Assert.Equal(3, h.Vm.Entries.Count);
        Assert.Equal(h.Loc.RoleOwnerLabel, h.Vm.Entries[0].RoleBadgeText);
        Assert.Equal(h.Loc.RoleModeratorLabel, h.Vm.Entries[1].RoleBadgeText);
        Assert.False(h.Vm.Entries[2].HasRoleBadge);
        Assert.False(h.Vm.Entries[1].CanManageTarget);
        Assert.True(h.Vm.Entries[2].CanManageTarget);
    }

    [Fact]
    public void Rebuild_SelfRowOnlineFollowsShowSelfOnlineStatus()
    {
        Harness h = new() { ShowSelfOnline = false };
        ConversationMemberItem[] members = [Member(s_me, "Me", RoomMemberRole.Member, online: true), Member(s_other, "Other", RoomMemberRole.Member, online: true)];

        h.Vm.ShowRows(h.Context.ActiveRoomId, members, callerIsAdmin: false);

        Assert.False(h.Vm.Entries[0].IsOnline);
        Assert.True(h.Vm.Entries[1].IsOnline);
    }

    [Fact]
    public void Rebuild_RequestsAvatarOnlyWhenNotCached()
    {
        Harness h = new();
        ConversationMemberItem[] members = [Member(s_other, "Other", RoomMemberRole.Member, avatar: s_avatar)];

        h.CachedAvatar = [1, 2];
        h.Vm.ShowRows(h.Context.ActiveRoomId, members, callerIsAdmin: false);
        Assert.Empty(h.AvatarRequests);
        Assert.Equal([1, 2], h.Vm.Entries[0].AvatarBytes);

        h.CachedAvatar = null;
        h.Vm.ShowRows(h.Context.ActiveRoomId, members, callerIsAdmin: false);
        Assert.Equal([s_avatar], h.AvatarRequests);
    }

    [Fact]
    public void Rebuild_AvatarCallbackSetsTheEntryBytes()
    {
        Harness h = new();
        h.Vm.ShowRows(h.Context.ActiveRoomId, [Member(s_other, "Other", RoomMemberRole.Member, avatar: s_avatar)], callerIsAdmin: false);

        h.AvatarCallbacks[0]([9, 8]);

        Assert.Equal([9, 8], h.Vm.Entries[0].AvatarBytes);
    }

    [Fact]
    public async Task EntrySetRole_Ok_ReloadsAndStoresTheMembers()
    {
        Harness h = new() { CanManage = true };
        h.Vm.ShowRows(h.Context.ActiveRoomId, [Member(s_other, "Other", RoomMemberRole.Member)], callerIsAdmin: true);
        _ = h.Session.SetRoomMemberRoleAsync(s_roomId, s_other, RoomMemberRole.Moderator, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        h.ReplyMembers(Member(s_other, "Other", RoomMemberRole.Moderator));

        await h.Vm.Entries[0].PromoteAdminCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = Assert.Single(h.Stored);
        Assert.Equal(h.Loc.RoleModeratorLabel, Assert.Single(h.Vm.Entries).RoleBadgeText);
    }

    [Fact]
    public async Task EntrySetRole_WithoutActiveRoom_DoesNothing()
    {
        Harness h = new(withRoom: false);
        h.Vm.ShowRows(h.Context.ActiveRoomId, [Member(s_other, "Other", RoomMemberRole.Member)], callerIsAdmin: true);

        await h.Vm.Entries[0].PromoteAdminCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await h.Session.DidNotReceiveWithAnyArgs().SetRoomMemberRoleAsync(default, default, default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task EntryRemove_Ok_ReloadsStoresAndUpdatesTheCount()
    {
        Harness h = new();
        h.Vm.ShowRows(h.Context.ActiveRoomId, [Member(s_other, "Other", RoomMemberRole.Member), Member(s_owner, "Owner", RoomMemberRole.Owner)], callerIsAdmin: true);
        _ = h.Session.RemoveRoomMemberAsync(s_roomId, s_other, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        h.ReplyMembers(Member(s_owner, "Owner", RoomMemberRole.Owner));

        await h.Vm.Entries[0].RemoveFromRoomCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = Assert.Single(h.Stored);
        _ = Assert.Single(h.Vm.Entries);
        Assert.Equal(h.Loc.FormatMemberCount(1), h.Vm.CountText);
    }

    [Fact]
    public async Task ReloadAndCount_StoresMembersAndUpdatesTheCount()
    {
        Harness h = new();
        h.ReplyMembers(Member(s_owner, "Owner", RoomMemberRole.Owner), Member(s_other, "Other", RoomMemberRole.Member));

        await h.Vm.ReloadAndCountAsync().ConfigureAwait(true);

        _ = Assert.Single(h.Stored);
        Assert.Equal(2, h.Vm.Entries.Count);
        Assert.Equal(h.Loc.FormatMemberCount(2), h.Vm.CountText);
    }
}
