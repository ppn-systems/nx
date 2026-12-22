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
using Nx.Shell.Services.Session;
using Nx.Socket.Chat;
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
public sealed class RoomSharingBlockedViewModelTests
{
    private static readonly Guid s_roomId = Guid.Parse("01930000-0000-7000-8000-00000000e2a1");

    private sealed class Harness
    {
        public IRoomManagementWorkspaceSession Session { get; } = Substitute.For<IRoomManagementWorkspaceSession>();

        public FakeActiveRoomContext Context { get; } = new();

        public bool CanManage { get; set; } = true;

        public bool IsOrganizationAdmin { get; set; }

        public List<ConversationRoomItem> Applied { get; } = [];

        public RoomSharingBlockedViewModel Vm { get; }

        public Harness(OpStatus status = OpStatus.Ok, bool omnichannel = false)
        {
            this.Context.ActiveRoomId = s_roomId;
            this.Context.IsOmnichannelRoom = omnichannel;
            this.Context.ActiveRoom = new ConversationRoomItem
            {
                RoomId = s_roomId,
                Section = WorkspaceSection.InternalChat,
                Kind = ConversationKind.PublicChannel,
                Title = "Team",
            };
            _ = this.Session.SetRoomSharingBlockedAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(status);
            this.Vm = new RoomSharingBlockedViewModel(this.Session, new LocalizationService(), this.Context, () => this.CanManage, () => this.IsOrganizationAdmin, this.Applied.Add);
        }
    }

    [Fact]
    public async Task Toggle_Manager_CallsSessionWithNegatedValueAndAppliesRoom()
    {
        Harness h = new();

        await h.Vm.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = h.Session.Received(1).SetRoomSharingBlockedAsync(s_roomId, true, Arg.Any<CancellationToken>());
        Assert.True(Assert.Single(h.Applied).IsSharingBlocked);
        Assert.True(h.Vm.IsBlocked);
    }

    [Fact]
    public async Task Toggle_NonManager_DoesNotCallSession()
    {
        Harness h = new() { CanManage = false };

        await h.Vm.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = h.Session.DidNotReceive().SetRoomSharingBlockedAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
        Assert.False(h.Vm.CanToggle);
        Assert.Empty(h.Applied);
    }

    [Fact]
    public async Task Toggle_OmnichannelRoom_DoesNotCallSession()
    {
        Harness h = new(omnichannel: true);

        await h.Vm.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = h.Session.DidNotReceive().SetRoomSharingBlockedAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
        Assert.Empty(h.Applied);
    }

    [Fact]
    public async Task Toggle_SessionReturnsForbidden_LeavesStateUnchanged()
    {
        Harness h = new(OpStatus.Forbidden);

        await h.Vm.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.False(h.Vm.IsBlocked);
        Assert.Empty(h.Applied);
    }

    [Fact]
    public void IsApplicable_OmnichannelRoom_IsFalse()
    {
        Assert.False(new Harness(omnichannel: true).Vm.IsApplicable);
        Assert.True(new Harness().Vm.IsApplicable);
    }

    [Fact]
    public void CanToggle_DirectRoomWithoutManageRights_IsEnabled()
    {
        Harness h = new() { CanManage = false };
        h.Context.ActiveRoom = h.Context.ActiveRoom! with { Kind = ConversationKind.Direct };

        Assert.True(h.Vm.CanToggle);
    }

    [Fact]
    public async Task CanToggle_OrganizationAdminNotModerator_IsTrue_AndToggleCallsSession()
    {
        Harness h = new() { CanManage = false, IsOrganizationAdmin = true };

        Assert.True(h.Vm.CanToggle);
        await h.Vm.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = h.Session.Received(1).SetRoomSharingBlockedAsync(s_roomId, true, Arg.Any<CancellationToken>());
    }

    [Fact]
    public void CanToggle_PlainMember_IsFalse()
        => Assert.False(new Harness { CanManage = false, IsOrganizationAdmin = false }.Vm.CanToggle);

    [Fact]
    public void CanToggle_OrganizationAdminInOmnichannelRoom_IsFalse()
        => Assert.False(new Harness(omnichannel: true) { CanManage = false, IsOrganizationAdmin = true }.Vm.CanToggle);

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void CanToggle_DirectRoomMember_IsTrueRegardlessOfRoles(bool canManage, bool isOrganizationAdmin)
    {
        Harness h = new() { CanManage = canManage, IsOrganizationAdmin = isOrganizationAdmin };
        h.Context.ActiveRoom = h.Context.ActiveRoom! with { Kind = ConversationKind.Direct };

        Assert.True(h.Vm.CanToggle);
    }

    [Fact]
    public void CanToggle_ModeratorNotOrganizationAdmin_IsTrue()
        => Assert.True(new Harness { CanManage = true, IsOrganizationAdmin = false }.Vm.CanToggle);

    [Fact]
    public async Task Toggle_DirectRoomWithoutManageRights_CallsSession()
    {
        Harness h = new() { CanManage = false };
        h.Context.ActiveRoom = h.Context.ActiveRoom! with { Kind = ConversationKind.Direct };

        await h.Vm.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = h.Session.Received(1).SetRoomSharingBlockedAsync(s_roomId, true, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void CanToggle_GroupRoom_FollowsManageRights(bool canManage, bool expected)
    {
        Harness h = new() { CanManage = canManage };

        Assert.Equal(expected, h.Vm.CanToggle);
    }

    [Fact]
    public void Refresh_AfterSwitchingRoom_RaisesCanToggleChangedAndUpdatesValue()
    {
        Harness h = new() { CanManage = false };
        List<string?> raised = [];
        h.Vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        Assert.False(h.Vm.CanToggle);

        h.Context.ActiveRoom = h.Context.ActiveRoom! with { Kind = ConversationKind.Direct };
        h.Vm.Refresh();

        Assert.Contains(nameof(RoomSharingBlockedViewModel.CanToggle), raised);
        Assert.True(h.Vm.CanToggle);

        h.Context.IsOmnichannelRoom = true;
        h.Vm.Refresh();
        Assert.False(h.Vm.CanToggle);
    }

    [Fact]
    public void SyncedSummary_IsSharingBlocked_ReachesConversationRoomItem()
    {
        ChatRoomSummarySnapshot snapshot = new(s_roomId, RoomKind.PublicChannel, "kenh", string.Empty, Guid.Empty, 1, 2, RoomMemberRole.Member, 0, 0, 0, 0, IsSharingBlocked: true);

        ConversationRoomItem item = WorkspaceModelMapper.MapRoomSummary(snapshot, Guid.Empty, new LocalizationService(), DateTimeOffset.UtcNow);

        Assert.True(item.IsSharingBlocked);
    }
}
