// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Rooms;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Workspace.Notifications;
using Xunit;

namespace Nx.UI.Tests.Conversations;

public sealed class ConversationSidebarBadgeTests
{
    private static readonly Guid s_active = NotifyLevelWorkspaceHarness.ActiveRoom;
    private static readonly Guid s_other = NotifyLevelWorkspaceHarness.OtherRoom;

    [Fact]
    public async Task FilterRooms_NoneLevelRoom_ContributesOnlyMentionCountToPriorityBadges()
    {
        (int _, int priority) = await TotalsAsync(Room(ConversationKind.PrivateChannel, NotifyLevel.None)).ConfigureAwait(true);
        Assert.Equal(2, priority);

        (int _, int directPriority) = await TotalsAsync(Room(ConversationKind.Direct, NotifyLevel.None)).ConfigureAwait(true);
        Assert.Equal(2, directPriority);
    }

    [Fact]
    public async Task FilterRooms_NoneLevelRoom_IsExcludedFromInternalUnreadTotal()
    {
        (int unread, int _) = await TotalsAsync(Room(ConversationKind.PrivateChannel, NotifyLevel.None)).ConfigureAwait(true);
        Assert.Equal(0, unread);
    }

    [Fact]
    public async Task FilterRooms_MentionsLevelChannel_StillCountsUnreadInInternalUnreadTotal()
    {
        (int unread, int _) = await TotalsAsync(Room(ConversationKind.PrivateChannel, NotifyLevel.Mentions)).ConfigureAwait(true);
        Assert.Equal(5, unread);
    }

    [Fact]
    public async Task FilterRooms_MutedRoom_TotalsAreUnchanged()
    {
        ConversationRoomItem muted = Room(ConversationKind.PrivateChannel, NotifyLevel.All) with { IsMuted = true, MutedUntilUtc = DateTimeOffset.MaxValue };
        (int unread, int priority) = await TotalsAsync(muted).ConfigureAwait(true);
        Assert.Equal(5, unread);
        Assert.Equal(2, priority);
    }

    [Fact]
    public async Task FilterRooms_MutedOmnichannelRoom_IsExcludedFromOmnichannelAndPriorityTotals()
    {
        ConversationRoomItem omni = Room(ConversationKind.ExternalCustomer, NotifyLevel.Default) with
        {
            Section = WorkspaceSection.Omnichannel,
            IsMuted = true,
            MutedUntilUtc = DateTimeOffset.MaxValue,
        };
        NotifyLevelWorkspaceHarness h = new([NotifyLevelWorkspaceHarness.Room(s_active, ConversationKind.PublicChannel, NotifyLevel.Default), omni]);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.Vm.InitializeAsync().ConfigureAwait(true);
            Assert.Equal(0, h.Vm.ConversationList.OmnichannelUnreadTotal);
            Assert.Equal(0, h.Vm.ConversationList.ScopePriorityBadgeCount);
        }
    }

    [Fact]
    public async Task FilterRooms_OmnichannelRoom_IgnoresNotifyLevel()
    {
        ConversationRoomItem omni = Room(ConversationKind.ExternalCustomer, NotifyLevel.None) with { Section = WorkspaceSection.Omnichannel };
        NotifyLevelWorkspaceHarness h = new([NotifyLevelWorkspaceHarness.Room(s_active, ConversationKind.PublicChannel, NotifyLevel.Default), omni]);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.Vm.InitializeAsync().ConfigureAwait(true);
            Assert.Equal(5, h.Vm.ConversationList.OmnichannelUnreadTotal);
            Assert.Equal(5, h.Vm.ConversationList.ScopePriorityBadgeCount);
        }
    }

    private static ConversationRoomItem Room(ConversationKind kind, NotifyLevel level)
        => NotifyLevelWorkspaceHarness.Room(s_other, kind, level, unread: 5, mentions: 2);

    private static async Task<(int InternalUnread, int Priority)> TotalsAsync(ConversationRoomItem room)
    {
        NotifyLevelWorkspaceHarness h = new([NotifyLevelWorkspaceHarness.Room(s_active, ConversationKind.PublicChannel, NotifyLevel.Default), room]);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.Vm.InitializeAsync().ConfigureAwait(true);
            return (h.Vm.ConversationList.InternalUnreadTotal, h.Vm.ConversationList.ScopePriorityBadgeCount);
        }
    }
}
