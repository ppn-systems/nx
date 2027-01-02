// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Workspace.Notifications;
using Nx.UI.ViewModels.Workspace.Conversations;
using Xunit;

namespace Nx.UI.Tests.Conversations;

public sealed class ConversationMarkerListTests
{
    private static readonly Guid s_zaloOld = Guid.Parse("01930000-0000-7000-8000-00000000c001");
    private static readonly Guid s_zaloNew = Guid.Parse("01930000-0000-7000-8000-00000000c002");
    private static readonly Guid s_facebook = Guid.Parse("01930000-0000-7000-8000-00000000c003");
    private static readonly Guid s_dummy = Guid.Parse("01930000-0000-7000-8000-00000000c0ff");
    private static readonly Guid s_account = Guid.Parse("01930000-0000-7000-8000-00000000c0aa");

    private static ConversationRoomItem Omni(Guid id, int hoursAgo, ChannelKind channel = ChannelKind.ZaloPersonal, int unread = 0) => new()
    {
        RoomId = id,
        Section = WorkspaceSection.Omnichannel,
        Kind = ConversationKind.ExternalCustomer,
        ExternalChannel = channel,
        ChannelAccountId = s_account,
        Title = "khach-" + id.ToString("N")[^4..],
        UnreadCount = unread,
        LastSeq = unread,
        LastActivityAtUtc = NotifyLevelWorkspaceHarness.Now.AddHours(-hoursAgo),
    };

    private static ConversationRoomItem Internal() => NotifyLevelWorkspaceHarness.Room(
        NotifyLevelWorkspaceHarness.ActiveRoom,
        ConversationKind.PublicChannel,
        NotifyLevel.Default);

    private static async Task<NotifyLevelWorkspaceHarness> StartAsync(string[] permissions, bool manager, params ConversationRoomItem[] omni)
    {
        // The newest dummy room is the one the section switch opens, so the rooms under test stay untouched.
        NotifyLevelWorkspaceHarness h = new([Internal(), Omni(s_dummy, 0), .. omni]);
        _ = h.Session.ChannelAccounts.IsChannelAccountManager(Arg.Any<Guid>()).Returns(manager);
        _ = h.Session.OmnichannelPermissions.Returns(OmnichannelPermissionSet.Create(permissions));
        _ = h.Session.SetRoomPreferenceAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<long>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        _ = h.Session.CustomerConversations.SetOmnichannelManualUnreadAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        await h.Vm.InitializeAsync().ConfigureAwait(true);
        h.Session.OmnichannelPermissionsChanged += Raise.Event<Action<OmnichannelPermissionSet>>(OmnichannelPermissionSet.Create(permissions));
        await h.Vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
        return h;
    }

    private static void PushRoom(NotifyLevelWorkspaceHarness h, ConversationRoomItem room)
        => h.Session.CustomerConversations.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(room);

    [Fact]
    public async Task PinnedOmnichannelRoom_SortsAboveNewerRoom_InItsSection()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync([], false, Omni(s_zaloOld, 5), Omni(s_zaloNew, 1)).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Assert.Equal([s_dummy, s_zaloNew, s_zaloOld], h.Vm.ConversationList.Conversations.Select(c => c.RoomId));

            PushRoom(h, Omni(s_zaloOld, 5) with { IsPinned = true });

            Assert.Equal([s_zaloOld, s_dummy, s_zaloNew], h.Vm.ConversationList.Conversations.Select(c => c.RoomId));
            Assert.True(h.Vm.ConversationList.Conversations[0].IsPinned);
        }
    }

    [Fact]
    public async Task MutedOmnichannelRoom_RowShowsMuteIcon_AndIsExcludedFromSectionBadge()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync([], false, Omni(s_zaloOld, 5, unread: 4), Omni(s_zaloNew, 1, unread: 2)).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Assert.Equal(6, h.Vm.ConversationList.OmnichannelUnreadTotal);

            PushRoom(h, Omni(s_zaloOld, 5, unread: 4) with { IsMuted = true, MutedUntilUtc = DateTimeOffset.MaxValue });

            Assert.True(h.Vm.ConversationList.Conversations.Single(c => c.RoomId == s_zaloOld).IsMuted);
            Assert.False(h.Vm.ConversationList.Conversations.Single(c => c.RoomId == s_zaloNew).IsMuted);
            Assert.Equal(2, h.Vm.ConversationList.OmnichannelUnreadTotal);
            Assert.Equal(2, h.Vm.ConversationList.ScopePriorityBadgeCount);
        }
    }

    [Fact]
    public async Task ExpiredTimedMute_StopsExcludingTheRoom()
    {
        DateTimeOffset past = NotifyLevelWorkspaceHarness.Now.AddHours(-1);
        NotifyLevelWorkspaceHarness h = await StartAsync([], false, Omni(s_zaloOld, 5, unread: 4) with { IsMuted = true, MutedUntilUtc = past }).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Assert.Equal(4, h.Vm.ConversationList.OmnichannelUnreadTotal);
            Assert.False(h.Vm.ConversationList.Conversations.Single(c => c.RoomId == s_zaloOld).IsMuted);
        }
    }

    [Fact]
    public async Task ManualUnread_ShowsDot_OnlyWithoutNumericBadge()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync([], false, Omni(s_zaloOld, 5) with { IsMarkedUnread = true }, Omni(s_zaloNew, 1, unread: 3) with { IsMarkedUnread = true }).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Assert.True(h.Vm.ConversationList.Conversations.Single(c => c.RoomId == s_zaloOld).ShowsUnreadDot);
            ConversationListItemViewModel counted = h.Vm.ConversationList.Conversations.Single(c => c.RoomId == s_zaloNew);
            Assert.True(counted.HasUnread);
            Assert.False(counted.ShowsUnreadDot);
        }
    }

    [Fact]
    public async Task UnreadFilter_IncludesManualUnreadRoom()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync([], false, Omni(s_zaloOld, 5) with { IsMarkedUnread = true }, Omni(s_zaloNew, 1)).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.ConversationList.FilterTabs.Single(t => t.Kind == ConversationFilterKind.Unread).SelectCommand.Execute(null);

            Assert.Equal(s_zaloOld, Assert.Single(h.Vm.ConversationList.Conversations).RoomId);
        }
    }

    [Fact]
    public async Task ToggleConversationPin_WithoutRight_SetsPermissionError_AndSendsNothing()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync([OmnichannelPermissions.Read], false, Omni(s_zaloOld, 5)).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.Vm.ConversationList.ToggleConversationPinCommand.ExecuteAsync(s_zaloOld).ConfigureAwait(true);

            Assert.True(h.Vm.CustomerInfo.HasOmnichannelError);
            _ = await h.Session.DidNotReceive().SetRoomPreferenceAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<long>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ToggleConversationPin_WithAssign_CallsSetRoomPreferenceWithInvertedPin()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync([OmnichannelPermissions.Assign], false, Omni(s_zaloOld, 5)).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.Vm.ConversationList.ToggleConversationPinCommand.ExecuteAsync(s_zaloOld).ConfigureAwait(true);

            _ = await h.Session.Received(1).SetRoomPreferenceAsync(s_zaloOld, true, 0, false, Arg.Any<CancellationToken>()).ConfigureAwait(true);
            Assert.False(h.Vm.CustomerInfo.HasOmnichannelError);
        }
    }

    [Fact]
    public async Task ToggleConversationUnread_AsAccountManager_CallsManualUnread()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync([OmnichannelPermissions.Read], true, Omni(s_zaloOld, 5)).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.Vm.ConversationList.ToggleConversationUnreadCommand.ExecuteAsync(s_zaloOld).ConfigureAwait(true);

            _ = await h.Session.CustomerConversations.Received(1).SetOmnichannelManualUnreadAsync(s_zaloOld, true, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task OpeningManualUnreadRoom_SendsClear_OnlyWhenAllowed(bool allowed, int expectedCalls)
    {
        string[] permissions = allowed ? [OmnichannelPermissions.Assign] : [OmnichannelPermissions.Read];
        NotifyLevelWorkspaceHarness h = await StartAsync(permissions, false, Omni(s_zaloOld, 5) with { IsMarkedUnread = true }).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.Vm.SelectRoomAsync(s_zaloOld).ConfigureAwait(true);

            _ = await h.Session.CustomerConversations.Received(expectedCalls).SetOmnichannelManualUnreadAsync(s_zaloOld, false, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task FacebookRoom_OffersNoMarkers_NoContextMenuFlag_DrawerButtonsHidden()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync([OmnichannelPermissions.Assign], true, Omni(s_facebook, 1, ChannelKind.FacebookPage)).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.Vm.SelectRoomAsync(s_facebook).ConfigureAwait(true);

            Assert.False(h.Vm.ConversationList.Conversations.Single(c => c.RoomId == s_facebook).OffersMarkers);
            Assert.False(h.Vm.Room.ActiveRoomOffersMarkers);
        }
    }

    [Fact]
    public async Task ZaloRoom_DrawerButtonsDisabled_WithoutRight()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync([OmnichannelPermissions.Read], false, Omni(s_zaloOld, 5)).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.Vm.SelectRoomAsync(s_zaloOld).ConfigureAwait(true);

            Assert.True(h.Vm.Room.ActiveRoomOffersMarkers);
            Assert.False(h.Vm.Room.CanSetActiveRoomMarkers);
        }
    }
}
