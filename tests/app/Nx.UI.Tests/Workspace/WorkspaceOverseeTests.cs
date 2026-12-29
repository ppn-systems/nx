// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Workspace;

/// <summary>Oversee entry: read-only room opening, no read marking, capability gating and localized banner.</summary>
public sealed class WorkspaceOverseeTests
{
    private static async Task WithWorkspaceAsync(bool granted, string culture, Func<ShowcaseWorkspaceSession, WorkspaceViewModel, Task> body)
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 13, 15, 0, TimeSpan.Zero));
        ShowcaseWorkspaceSession session = new(time);
        session.SetOverseePermission(granted);
        await using (session.ConfigureAwait(true))
        {
            LocalizationService loc = new() { Locale = culture == "en-US" ? AppLocale.English : AppLocale.Vietnamese };
            WorkspaceViewModel ws = new(session, new SynchronousUIDispatcher(), loc, new InMemoryFilePickerService(), time);
            await using (ws.ConfigureAwait(true))
            {
                await ws.InitializeAsync().ConfigureAwait(true);
                await body(session, ws).ConfigureAwait(true);
            }
        }
    }

    private static async Task OpenListingAsync(WorkspaceViewModel ws)
    {
        if (ws.Oversee.IsOpen)
        {
            await ws.Oversee.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);
        }

        await ws.Oversee.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);
    }

    [Fact]
    public async Task OpenOverseeRoom_SetsIsOverseeReadOnlyAndHidesComposer()
    {
        await WithWorkspaceAsync(true, "en-US", async (_, ws) =>
        {
            await OpenListingAsync(ws).ConfigureAwait(true);
            ConversationRoomItem room = Assert.Single(ws.Oversee.Rooms);
            await ws.SelectRoomAsync(room.RoomId).ConfigureAwait(true);
            Assert.True(ws.Room.IsOverseeReadOnly);
            Assert.False(ws.MessageComposer.IsComposerVisible);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task OpenOverseeRoom_DoesNotCallSyncRoomOrMarkRoomRead()
    {
        await WithWorkspaceAsync(true, "en-US", async (session, ws) =>
        {
            await OpenListingAsync(ws).ConfigureAwait(true);
            Guid roomId = ws.Oversee.Rooms.Single().RoomId;
            await ws.SelectRoomAsync(roomId).ConfigureAwait(true);
            Assert.DoesNotContain(session.MarkReadHistory, h => h.RoomId == roomId);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task OverseeEntry_HiddenWithoutOverseeCapability()
    {
        await WithWorkspaceAsync(false, "en-US", async (_, ws) =>
        {
            Assert.False(ws.Oversee.IsAvailable);
            await OpenListingAsync(ws).ConfigureAwait(true);
            Assert.Empty(ws.Oversee.Rooms);
            Assert.Equal(ws.L.OverseeAccessDenied, ws.Oversee.StatusText);
        }).ConfigureAwait(true);
    }

    private static readonly ConversationRoomItem s_own = EmptyListSession.Chat("kênh của tôi", 1) with { UnreadCount = 3, LastSeq = 3 };
    private static readonly ConversationRoomItem s_other = EmptyListSession.Chat("kênh khác", 2) with { LastActivityAtUtc = EmptyListSession.Chat().LastActivityAtUtc.AddHours(1) };
    private static readonly ConversationRoomItem s_seen = EmptyListSession.Chat("Phòng 1", 3) with { IsOverseeReadOnly = true };
    private static readonly ConversationRoomItem s_gone = EmptyListSession.Chat("Phòng 2", 4) with { IsOverseeReadOnly = true, IsDeleted = true };

    private static void Pages(EmptyListSession list, Guid after, bool hasMore, params ConversationRoomItem[] rooms)
        => _ = list.Session.ListOverseeRoomsAsync(after, 50, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<(OpStatus, bool, IReadOnlyList<ConversationRoomItem>)>((OpStatus.Ok, hasMore, rooms)));

    private static async Task WithListAsync(Func<EmptyListSession, WorkspaceViewModel, Task> body, bool compact = false)
    {
        EmptyListSession list = new(OverseeViewModel.Permission);
        list.Served(s_own, s_other);
        Pages(list, Guid.Empty, true, s_seen, s_gone);
        WorkspaceViewModel ws = list.Create();
        await using (ws.ConfigureAwait(true))
        {
            ws.Navigation.IsCompactLayout = compact;
            await ws.InitializeAsync().ConfigureAwait(true);
            await body(list, ws).ConfigureAwait(true);
        }
    }

    private static Task ToggleAsync(WorkspaceViewModel ws) => ws.Oversee.ToggleCommand.ExecuteAsync(null);

    private static IEnumerable<string> Titles(WorkspaceViewModel ws) => ws.ConversationList.Conversations.Select(static c => c.Title).Order(StringComparer.Ordinal);

    [Fact]
    public async Task Close_TakesTheOverseenRoomsOut_AndLeavesTheMembersOwn()
    {
        await WithListAsync(async (list, ws) =>
        {
            await ws.SelectRoomAsync(s_other.RoomId).ConfigureAwait(true);
            Assert.False(ws.Oversee.IsOpen);
            Assert.Equal(ws.L.OverseeEntryLabel, ws.Oversee.EntryLabel);

            await ToggleAsync(ws).ConfigureAwait(true);
            Assert.True(ws.Oversee.IsOpen);
            Assert.Equal(ws.L.OverseeCloseLabel, ws.Oversee.EntryLabel);
            Assert.Equal(4, ws.ConversationList.Conversations.Count);
            list.Session.DidNotReceive().CloseOverseeRooms();

            await ToggleAsync(ws).ConfigureAwait(true);

            list.Session.Received(1).CloseOverseeRooms();
            Assert.False(ws.Oversee.IsOpen);
            Assert.False(ws.Oversee.HasMore);
            Assert.Empty(ws.Oversee.Rooms);
            Assert.Equal(["kênh của tôi", "kênh khác"], Titles(ws));
            Assert.Equal(s_other.RoomId, ws.Room.ActiveRoomId);
            Assert.Equal(s_other.RoomId, ws.ConversationList.SelectedConversation!.RoomId);
            Assert.Equal(3, ws.ConversationList.Conversations.Single(static c => c.RoomId == s_own.RoomId).UnreadCount);
        }).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Close_WithAnOverseenRoomOpen_LeavesNoRoomOpen(bool compact)
    {
        await WithListAsync(async (_, ws) =>
        {
            await ToggleAsync(ws).ConfigureAwait(true);
            await ws.SelectRoomAsync(s_gone.RoomId).ConfigureAwait(true);
            Assert.True(ws.Room.IsOverseeReadOnly);
            Assert.Equal($"{ws.L.OverseeDeletedRoom}. {ws.L.Get("OverseeBannerText")}", ws.Room.OverseeBannerText);

            await ToggleAsync(ws).ConfigureAwait(true);

            Assert.Equal(Guid.Empty, ws.Room.ActiveRoomId);
            Assert.False(ws.Room.IsOverseeReadOnly);
            Assert.False(ws.Room.IsOverseenRoomDeleted);
            Assert.False(ws.Navigation.IsMobileConversationOpen);
            Assert.Null(ws.ConversationList.SelectedConversation);
            Assert.Empty(ws.MessageTimeline.TimelineEntries);
        }, compact).ConfigureAwait(true);
    }

    [Fact]
    public async Task DeletedChannel_IsMarkedOnItsRowAndInItsBanner_ALiveOneIsNot()
    {
        await WithListAsync(async (_, ws) =>
        {
            await ToggleAsync(ws).ConfigureAwait(true);
            Assert.Equal(ws.L.OverseeDeletedRoom, ws.ConversationList.Conversations.Single(static c => c.RoomId == s_gone.RoomId).PreviewText);
            Assert.Equal(string.Empty, ws.ConversationList.Conversations.Single(static c => c.RoomId == s_seen.RoomId).PreviewText);

            await ws.SelectRoomAsync(s_gone.RoomId).ConfigureAwait(true);
            await ws.SelectRoomAsync(s_seen.RoomId).ConfigureAwait(true);
            Assert.Equal(ws.L.Get("OverseeBannerText"), ws.Room.OverseeBannerText);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task Close_WhileAPageIsBeingLoaded_DropsIt_AndTheListingOpensAgain()
    {
        await WithListAsync(async (list, ws) =>
        {
            TaskCompletionSource<(OpStatus, bool, IReadOnlyList<ConversationRoomItem>)> late = new();
            _ = list.Session.ListOverseeRoomsAsync(s_gone.RoomId, 50, Arg.Any<CancellationToken>()).Returns(late.Task);
            await ToggleAsync(ws).ConfigureAwait(true);
            Task next = ws.Oversee.LoadMoreCommand.ExecuteAsync(null);

            await ToggleAsync(ws).ConfigureAwait(true);
            late.SetResult((OpStatus.Ok, true, [EmptyListSession.Chat("Phòng muộn", 9) with { IsOverseeReadOnly = true }]));
            await next.ConfigureAwait(true);

            Assert.Equal(["kênh của tôi", "kênh khác"], Titles(ws));
            Assert.False(ws.Oversee.IsOpen);
            Assert.False(ws.Oversee.HasMore);
            Assert.Empty(ws.Oversee.Rooms);

            await ToggleAsync(ws).ConfigureAwait(true);
            Assert.True(ws.Oversee.IsOpen);
            Assert.True(ws.Oversee.HasMore);
            Assert.Equal(["Phòng 1", "Phòng 2", "kênh của tôi", "kênh khác"], Titles(ws));
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task Close_WhileAnOverseenRoomIsStillOpening_DoesNotAskForItsMessages()
    {
        await WithListAsync(async (list, ws) =>
        {
            TaskCompletionSource<IReadOnlyList<ChatMessageItem>> disk = new();
            _ = list.Session.LoadCachedMessagesAsync(s_seen.RoomId, Arg.Any<CancellationToken>()).Returns(disk.Task);
            await ToggleAsync(ws).ConfigureAwait(true);
            Task opening = ws.SelectRoomAsync(s_seen.RoomId);

            await ToggleAsync(ws).ConfigureAwait(true);
            disk.SetResult([]);
            await opening.ConfigureAwait(true);

            _ = list.Session.DidNotReceive().LoadMessagesAsync(s_seen.RoomId, Arg.Any<CancellationToken>());
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task ReloadedRoomList_KeepingTheOpenOverseenRoom_TheEntryStillCloses()
    {
        await WithListAsync(async (list, ws) =>
        {
            await ToggleAsync(ws).ConfigureAwait(true);
            await ws.SelectRoomAsync(s_seen.RoomId).ConfigureAwait(true);

            list.Connect(WorkspaceConnectionState.Reconnecting);
            list.Connect(WorkspaceConnectionState.Connected);

            Assert.Empty(ws.Oversee.Rooms);
            Assert.True(ws.Oversee.IsOpen);
            await ToggleAsync(ws).ConfigureAwait(true);
            Assert.Equal(["kênh của tôi", "kênh khác"], Titles(ws));
            Assert.False(ws.Oversee.IsOpen);
        }).ConfigureAwait(true);
    }

    [Theory]
    [InlineData("room")]
    [InlineData("same room")]
    [InlineData("filter")]
    [InlineData("section")]
    [InlineData("listing")]
    public async Task NothingToOversee_GoesAwayByItself(string act)
    {
        await WithListAsync(async (list, ws) =>
        {
            await ws.SelectRoomAsync(s_own.RoomId).ConfigureAwait(true);
            Pages(list, Guid.Empty, false);
            await ToggleAsync(ws).ConfigureAwait(true);
            Assert.Equal(ws.L.OverseeRoomListEmpty, ws.Oversee.StatusText);

            switch (act)
            {
                case "room":
                    await ws.SelectRoomAsync(s_other.RoomId).ConfigureAwait(true);
                    break;
                case "same room":
                    // A phone back on its list: picking the room left behind opens it again.
                    ws.ConversationList.SelectedConversation = null;
                    ws.ConversationList.SelectedConversation = ws.ConversationList.Conversations.Single(static c => c.RoomId == s_own.RoomId);
                    break;
                case "filter":
                    ws.ConversationList.FilterTabs[1].SelectCommand.Execute(null);
                    break;
                case "section":
                    await ws.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Contacts).ConfigureAwait(true);
                    break;
                default:
                    Pages(list, Guid.Empty, false, s_seen);
                    await ToggleAsync(ws).ConfigureAwait(true);
                    break;
            }

            Assert.Equal(string.Empty, ws.Oversee.StatusText);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task EntryLabel_FollowsTheLanguage()
    {
        EmptyListSession list = new(OverseeViewModel.Permission);
        LocalizationService loc = new() { Locale = AppLocale.Vietnamese };
        WorkspaceViewModel ws = list.Create(loc);
        await using (ws.ConfigureAwait(true))
        {
            List<string?> changed = [];
            ws.Oversee.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

            loc.Locale = AppLocale.English;

            Assert.Contains(nameof(OverseeViewModel.EntryLabel), changed);
            Assert.Equal("Oversee", ws.Oversee.EntryLabel);
        }
    }

    [Theory]
    [InlineData("vi-VN")]
    [InlineData("en-US")]
    public async Task OverseeBanner_VisibleAndLocalized_ViAndEn(string culture)
    {
        await WithWorkspaceAsync(true, culture, async (_, ws) =>
        {
            await OpenListingAsync(ws).ConfigureAwait(true);
            await ws.SelectRoomAsync(ws.Oversee.Rooms.Single().RoomId).ConfigureAwait(true);
            Assert.True(ws.Room.IsOverseeReadOnly);
            Assert.False(string.IsNullOrWhiteSpace(ws.Room.OverseeBannerText));
            Assert.NotEqual("OverseeBannerText", ws.Room.OverseeBannerText);
        }).ConfigureAwait(true);
    }
}
