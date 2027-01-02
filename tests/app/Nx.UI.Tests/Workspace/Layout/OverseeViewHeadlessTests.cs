// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.Shell.Platform;
using Nx.Shell.Services.Rooms;
using Nx.Socket.Chat.Abstractions;
using Nx.Socket.Chat.Oversee;
using Nx.UI.Components.Views.Conversations;
using Nx.UI.Components.Views.Workspace;
using Nx.UI.Core.Localization;
using Nx.UI.Components.Views.Timeline;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Xunit;

namespace Nx.UI.Tests.Workspace.Layout;

/// <summary>The oversee entry, the next page and the empty answer, seen and pressed in the conversation list.</summary>
[Collection("Headless")]
public sealed class OverseeViewHeadlessTests
{
    private const string Permission = PermissionNames.ComplianceOverseeRead;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Desktop_EntryInTheListHeader_OnlyWithTheRight(bool granted)
    {
        EmptyListSession list = granted ? new(Permission) : new();
        Pages(list, (false, [Overseen(1)]));

        await RunAsync(list, compact: false, async (vm, view, window) =>
        {
            Button entry = Find<Button>(view, "OverseeButton");
            Assert.Equal(granted, entry.IsEffectivelyVisible);
            Assert.Equal(vm.L.OverseeEntryLabel, AutomationProperties.GetName(entry));
            if (granted)
            {
                Press(window, entry);
                Assert.Equal(["Phòng 1"], Titles(vm));
            }

            await Task.CompletedTask.ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Entry_OpensAndClosesTheListing_AndSaysWhich(bool compact)
    {
        EmptyListSession list = new(Permission);
        Pages(list, (false, [Overseen(1), Overseen(2) with { IsDeleted = true, LastMessageSenderPrefix = "Quốc Bảo: " }]));

        await RunAsync(list, compact, async (vm, view, window) =>
        {
            Button header = Find<Button>(view, "OverseeButton");
            Button menu = Find<Button>(view, "ConversationMoreButton");
            Button entry = compact ? MenuItem(menu) : header;
            foreach (bool open in (bool[])[true, false])
            {
                if (compact)
                {
                    Press(window, menu);
                }

                Press(window, entry);
                if (compact)
                {
                    // The menu goes with the choice: what its entry says now is read in the menu opened again.
                    Assert.False(menu.Flyout!.IsOpen);
                    Press(window, menu);
                }

                string label = open ? vm.L.OverseeCloseLabel : vm.L.OverseeEntryLabel;
                Assert.Equal(label, AutomationProperties.GetName(entry));
                if (compact)
                {
                    Assert.Equal(label, ((TextBlock)entry.Content!).Text);
                    menu.Flyout!.Hide();
                    HeadlessPump.Run(4);
                }
                else
                {
                    Assert.Equal(label, ToolTip.GetTip(entry));
                    // Pressed in, it stands out: the accent on its soft ground.
                    Assert.Equal(ColorOf(entry, open ? "Nx.Accent" : "Nx.TextSecondary"), ((ISolidColorBrush)entry.Foreground!).Color);
                    Assert.Equal(open ? ColorOf(entry, "Nx.AccentSoft") : Colors.Transparent, ((ISolidColorBrush)entry.Background!).Color);
                }

                ListBox rows = Find<ListBox>(view, "ConversationsListBox");
                Assert.Equal(open ? 2 : 0, Titles(vm).Count());
                if (open)
                {
                    // The whole preview line: no sender before the label.
                    Assert.Contains(vm.L.OverseeDeletedRoom, WholeLines(rows, "Phòng 2"));
                    Assert.DoesNotContain(vm.L.OverseeDeletedRoom, Lines(rows, "Phòng 1"));
                }
            }

            await Task.CompletedTask.ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeletedChannel_TheBannerSaysSo(bool compact)
    {
        ConversationRoomItem gone = Overseen(2) with { IsDeleted = true };

        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                EmptyListSession list = new(Permission);
                Pages(list, (false, [gone]));
                WorkspaceViewModel vm = list.Create();
                await using (vm.ConfigureAwait(true))
                {
                    await vm.InitializeAsync().ConfigureAwait(true);
                    vm.Navigation.IsCompactLayout = compact;
                    TimelineBannersView view = new() { DataContext = vm };
                    Window window = HeadlessWindows.Track(new Window { Width = compact ? 390 : 760, Height = 300, Content = view }).Themed();
                    window.Show();
                    try
                    {
                        await vm.Oversee.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);
                        await vm.SelectRoomAsync(gone.RoomId).ConfigureAwait(true);
                        HeadlessPump.Run(4);

                        Border banner = Find<Border>(view, "OverseeBanner");
                        Assert.True(banner.IsEffectivelyVisible);
                        TextBlock text = banner.GetVisualDescendants().OfType<TextBlock>().Single();
                        Assert.StartsWith(vm.L.OverseeDeletedRoom, text.Text, StringComparison.Ordinal);

                        // Wrapped inside the banner, not cut off at its edge.
                        Assert.True(text.TranslatePoint(new Point(text.Bounds.Width, 0), banner)!.Value.X <= banner.Bounds.Width);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LoadMore_IsThereWhileThereIsMore_AndPressingItAsksTheNextPage(bool compact)
    {
        EmptyListSession list = new(Permission);
        Pages(list, (true, [Overseen(1), Overseen(2)]), (false, [Overseen(3)]));

        await RunAsync(list, compact, async (vm, view, window) =>
        {
            Button more = Find<Button>(view, "OverseeLoadMoreButton");
            Assert.False(more.IsEffectivelyVisible);

            await vm.Oversee.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);
            HeadlessPump.Run(4);
            Assert.True(more.IsEffectivelyVisible);
            Assert.Equal(vm.L.OverseeLoadMore, more.Content);
            ViewPictures.Save(window, compact ? "oversee-more-phone" : "oversee-more-desktop");

            Assert.Equal(!compact, Find<Button>(view, "OverseeButton").IsEffectivelyVisible);
            Press(window, more);
            Assert.Equal(["Phòng 1", "Phòng 2", "Phòng 3"], Titles(vm).Order());
            Assert.False(more.IsEffectivelyVisible);
            _ = list.Session.Oversee.Received(1).ListRoomsAsync(Overseen(2).RoomId, 50, Arg.Any<CancellationToken>());
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task LoadMore_NotShownWhereNoOverseenRoomIsListed()
    {
        EmptyListSession list = new(Permission);
        Pages(list, (true, [Overseen(1)]));

        await RunAsync(list, compact: false, async (vm, view, _) =>
        {
            await vm.Oversee.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);
            HeadlessPump.Run(4);
            Button more = Find<Button>(view, "OverseeLoadMoreButton");
            Assert.True(more.IsEffectivelyVisible);

            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            HeadlessPump.Run(4);
            Assert.False(more.IsEffectivelyVisible);
            Assert.False(Find<Button>(view, "OverseeButton").IsEffectivelyVisible);

            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.InternalChat).ConfigureAwait(true);
            vm.ConversationList.FilterTabs[1].SelectCommand.Execute(null);
            HeadlessPump.Run(4);
            Assert.Empty(vm.ConversationList.Conversations);
            Assert.False(more.IsEffectivelyVisible);
        }).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NothingToOversee_IsSaidUnderTheList_AndCanBeDismissed(bool compact)
    {
        EmptyListSession list = new(Permission);
        Pages(list, (false, []));

        await RunAsync(list, compact, async (vm, view, window) =>
        {
            Border strip = Find<Border>(view, "OverseeStatusStrip");
            Assert.False(strip.IsEffectivelyVisible);

            await vm.Oversee.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);
            HeadlessPump.Run(4);
            Assert.True(strip.IsEffectivelyVisible);
            Assert.Contains(strip.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == vm.L.OverseeRoomListEmpty);
            ViewPictures.Save(window, compact ? "oversee-none-phone" : "oversee-none-desktop");

            // The search results lie over the message as over the list.
            vm.ConversationList.SearchQuery = "phòng";
            HeadlessPump.Run(4);
            ScrollViewer results = Find<ScrollViewer>(view, "SidebarSearchResults");
            Assert.True(results.IsEffectivelyVisible);
            Assert.True(results.Bounds.Bottom >= strip.TranslatePoint(new Point(0, strip.Bounds.Height), (Visual)results.Parent!)!.Value.Y);
            vm.ConversationList.SearchQuery = string.Empty;

            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            HeadlessPump.Run(4);
            Assert.False(strip.IsEffectivelyVisible);
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.InternalChat).ConfigureAwait(true);
            HeadlessPump.Run(4);

            // The change of section ended the line; it is said again by a new listing.
            Assert.False(strip.IsEffectivelyVisible);
            await vm.Oversee.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);
            HeadlessPump.Run(4);
            Assert.True(strip.IsEffectivelyVisible);

            Press(window, Find<Button>(view, "DismissOverseeStatusButton"));
            Assert.False(strip.IsEffectivelyVisible);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task ReloadedRoomList_HasNoNextPage_AndDropsOneStillOnItsWay()
    {
        EmptyListSession list = new(Permission);
        TaskCompletionSource<(OpStatus, bool, IReadOnlyList<ConversationRoomItem>)> late = new();
        _ = list.Session.Oversee.ListRoomsAsync(Guid.Empty, 50, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<(OpStatus, bool, IReadOnlyList<ConversationRoomItem>)>((OpStatus.Ok, true, [Overseen(1)])));
        _ = list.Session.Oversee.ListRoomsAsync(Overseen(1).RoomId, 50, Arg.Any<CancellationToken>()).Returns(late.Task);

        await RunAsync(list, compact: false, async (vm, view, _) =>
        {
            await vm.Oversee.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);
            HeadlessPump.Run(4);
            Button more = Find<Button>(view, "OverseeLoadMoreButton");
            Assert.True(more.IsEffectivelyVisible);
            Task next = vm.Oversee.LoadMoreCommand.ExecuteAsync(null);

            list.Connect(WorkspaceConnectionState.Reconnecting);
            list.Connect(WorkspaceConnectionState.Connected);
            HeadlessPump.Run(4);
            Assert.Empty(Titles(vm));
            Assert.False(vm.Oversee.HasMore);

            late.SetResult((OpStatus.Ok, true, [Overseen(2)]));
            await next.ConfigureAwait(true);
            HeadlessPump.Run(4);
            Assert.Empty(Titles(vm));
            Assert.Empty(vm.Oversee.Rooms);
            Assert.False(more.IsEffectivelyVisible);
        }).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RightsChangedWhileOpen_TheEntryFollows(bool granted)
    {
        EmptyListSession list = granted ? new() : new(Permission);
        Pages(list, (true, [Overseen(1)]));

        await RunAsync(list, compact: false, async (vm, view, window) =>
        {
            Button entry = Find<Button>(view, "OverseeButton");
            Assert.Equal(!granted, entry.IsEffectivelyVisible);
            await vm.Oversee.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);
            HeadlessPump.Run(4);

            // What a sign-in after a lost connection does: the account is read again and the event raised.
            ServerAccountDescriptor account = list.Session.Account;
            _ = list.Session.Account.Returns(account with
            {
                EffectivePermissions = new HashSet<string>(granted ? [Permission] : [], StringComparer.OrdinalIgnoreCase),
            });
            list.Session.OrganizationProfile.OrganizationProfileChanged += Raise.Event<Action>();
            HeadlessPump.Run(4);

            Assert.Equal(granted, entry.IsEffectivelyVisible);
            Assert.False(Find<Button>(view, "OverseeLoadMoreButton").IsEffectivelyVisible && !granted);
        }).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false, 30)]
    [InlineData(true, 30)]
    [InlineData(false, 0)]
    public async Task NextPage_ArrivesAfterTheRoomsAlreadyShown(bool compact, int own)
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 10, 0, 0, TimeSpan.Zero));
        IOverseeSocketClient socket = Substitute.For<IOverseeSocketClient>();
        Guid[] ids = [.. Enumerable.Range(1, 4).Select(static i => Overseen(i).RoomId)];
        _ = socket.ListOverseeRoomsAsync(Guid.Empty, 50, Arg.Any<CancellationToken>()).Returns(Task.FromResult(Answer(true, ids[0], ids[1])));
        _ = socket.ListOverseeRoomsAsync(ids[1], 50, Arg.Any<CancellationToken>()).Returns(Task.FromResult(Answer(false, ids[2], ids[3])));
        OverseeSessionService service = new(socket, new FakeWorkspaceSessionState(), new LocalizationService(), time, static (messages, _, _) => Task.FromResult(messages));
        EmptyListSession list = new(Permission);
        _ = list.Session.Oversee.ListRoomsAsync(Arg.Any<Guid>(), 50, Arg.Any<CancellationToken>())
            .Returns(call => service.ListRoomsAsync(call.ArgAt<Guid>(0), 50, CancellationToken.None));

        // Rooms of the member's own, all older than the listing: thirty fill the list several times.
        list.Served([.. Enumerable.Range(100, own).Select(static i => EmptyListSession.Chat($"Kênh {i}", i))]);

        await RunAsync(list, compact, async (vm, view, window) =>
        {
            await vm.Oversee.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);
            HeadlessPump.Run(4);
            ListBox rows = Find<ListBox>(view, "ConversationsListBox");
            Assert.Equal(["Phòng 1", "Phòng 2"], Titles(vm).TakeLast(2));
            Assert.True(InSight(rows, "Phòng 1") && InSight(rows, "Phòng 2"));

            time.Advance(TimeSpan.FromMinutes(5));
            Press(window, Find<Button>(view, "OverseeLoadMoreButton"));
            Assert.Equal(["Phòng 1", "Phòng 2", "Phòng 3", "Phòng 4"], Titles(vm).TakeLast(4));

            // A listing opened again starts over, in the server's order.
            await vm.Oversee.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);
            time.Advance(TimeSpan.FromMinutes(5));
            await vm.Oversee.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);
            HeadlessPump.Run(4);
            Assert.Equal(["Phòng 1", "Phòng 2"], Titles(vm).Where(static title => title.StartsWith('P')).Take(2));
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task RoomOfTheMembersOwn_IsNotTimedByAnOverseenRoom()
    {
        ConversationRoomItem older = EmptyListSession.Chat("kênh cũ", 101);
        ConversationRoomItem other = EmptyListSession.Chat("kênh khác", 102) with { LastActivityAtUtc = older.LastActivityAtUtc.AddHours(-1) };
        EmptyListSession list = new(Permission);
        list.Served([older, other]);
        DateTimeOffset listedAt = older.LastActivityAtUtc.AddDays(1);
        Pages(list, (false, [Overseen(1) with { LastActivityAtUtc = listedAt }, Overseen(2) with { LastActivityAtUtc = listedAt.AddTicks(-1) }]));

        await RunAsync(list, compact: false, async (vm, view, window) =>
        {
            await vm.Oversee.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);

            // A room that appears here goes above the newest server time, then another gets a newer server time.
            list.Session.CustomerConversations.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(EmptyListSession.Chat("kênh mới", 103));
            HeadlessPump.Run(4);
            list.Session.CustomerConversations.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(other with { LastActivityAtUtc = older.LastActivityAtUtc.AddHours(1) });
            HeadlessPump.Run(4);

            Assert.Equal(["kênh khác", "kênh mới", "kênh cũ", "Phòng 1", "Phòng 2"], Titles(vm));
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task OpeningMoreRoomsThanTheListShows_BringsTheFirstOfThemIntoSight()
    {
        EmptyListSession list = new(Permission);
        list.Served([.. Enumerable.Range(100, 30).Select(static i => EmptyListSession.Chat($"Kênh {i}", i))]);
        DateTimeOffset listedAt = EmptyListSession.Chat().LastActivityAtUtc;
        Pages(list, (false, [.. Enumerable.Range(1, 30).Select(i => Overseen(i) with { LastActivityAtUtc = listedAt.AddTicks(-i) })]));

        await RunAsync(list, compact: false, async (vm, view, window) =>
        {
            await vm.Oversee.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);
            HeadlessPump.Run(4);

            ListBox rows = Find<ListBox>(view, "ConversationsListBox");
            Assert.True(InSight(rows, "Phòng 1"));
            Assert.False(InSight(rows, "Phòng 30"));
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task Desktop_HeaderAtTheSmallestWindowWithTheEntry_KeepsRoomForSearch()
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                AppShellViewModel shell = FakeWorkspaceShell.Create(new UIDispatcher());
                await using (shell.ConfigureAwait(true))
                {
                    WorkspaceView view = new() { DataContext = shell };

                    // One pixel narrower than 780 the layout is the phone's, which has no such button.
                    Window window = HeadlessWindows.Track(new Window { Width = 780, Height = 560, Content = view }).Themed();
                    window.Show();
                    try
                    {
                        HeadlessPump.Run(4);
                        Button entry = Find<Button>(view, "OverseeButton");
                        TextBox search = Find<TextBox>(view, "SearchInput");
                        Assert.True(entry.IsEffectivelyVisible);
                        Assert.True(search.Bounds.Width >= 100, $"search is {search.Bounds.Width} wide");
                        ViewPictures.Save(window, "header-smallest-desktop");
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    private static Color ColorOf(Control control, string key)
        => control.TryFindResource(key, control.ActualThemeVariant, out object? brush)
            ? ((ISolidColorBrush)brush!).Color
            : throw new InvalidOperationException($"No brush {key}.");

    // The item of the phone's menu exists once the menu has been made.
    private static Button MenuItem(Button menu)
        => ((Control)((Flyout)menu.Flyout!).Content!).GetLogicalDescendants().OfType<Button>().Single(static b => b.Name == "MobileOverseeItem");

    private static IEnumerable<string?> Lines(ListBox rows, string title)
        => rows.GetRealizedContainers()
            .Single(row => row.DataContext is ConversationListItemViewModel item && item.Title == title)
            .GetVisualDescendants()
            .OfType<TextBlock>()
            .Where(static t => t.IsEffectivelyVisible)
            .SelectMany(static t => t.Inlines is { Count: > 0 } runs ? runs.OfType<Run>().Select(static r => r.Text) : [t.Text]);

    private static IEnumerable<string?> WholeLines(ListBox rows, string title)
        => rows.GetRealizedContainers()
            .Single(row => row.DataContext is ConversationListItemViewModel item && item.Title == title)
            .GetVisualDescendants()
            .OfType<TextBlock>()
            .Where(static t => t.IsEffectivelyVisible)
            .Select(static t => t.Inlines is { Count: > 0 } runs ? string.Concat(runs.OfType<Run>().Select(static r => r.Text)) : t.Text);

    private static OverseeRoomsOutcome Answer(bool hasMore, params Guid[] ids)
        => new(
            OpStatus.Ok,
            hasMore,
            [.. ids.Select(static id => new OverseeRoomSnapshot(id, RoomKind.PublicChannel, $"Phòng {int.Parse(id.ToString()[^3..], CultureInfo.InvariantCulture)}", string.Empty, 1, 3, false))]);

    private static bool InSight(ListBox rows, string title)
        => rows.GetRealizedContainers().Any(row =>
            row.DataContext is ConversationListItemViewModel item
            && item.Title == title
            && row.TranslatePoint(new Point(0, row.Bounds.Height / 2), rows) is { Y: >= 0 } centre
            && centre.Y <= rows.Bounds.Height);

    private static ConversationRoomItem Overseen(int id)
        => EmptyListSession.Chat($"Phòng {id}", id) with { IsOverseeReadOnly = true };

    private static void Pages(EmptyListSession list, params (bool HasMore, ConversationRoomItem[] Rooms)[] pages)
    {
        Guid after = Guid.Empty;
        foreach ((bool hasMore, ConversationRoomItem[] rooms) in pages)
        {
            _ = list.Session.Oversee.ListRoomsAsync(after, 50, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<(OpStatus, bool, IReadOnlyList<ConversationRoomItem>)>((OpStatus.Ok, hasMore, rooms)));
            after = rooms.Length > 0 ? rooms[^1].RoomId : after;
        }
    }

    private static IEnumerable<string> Titles(WorkspaceViewModel vm) => vm.ConversationList.Conversations.Select(c => c.Title);

    private static T Find<T>(Visual view, string name)
        where T : Control
        => view.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private static void Press(Window window, Control control)
    {
        Point centre = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(centre, MouseButton.Left);
        window.MouseUp(centre, MouseButton.Left);
        HeadlessPump.Run(4);
    }

    private static async Task RunAsync(EmptyListSession list, bool compact, Func<WorkspaceViewModel, ConversationListView, Window, Task> body)
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                WorkspaceViewModel vm = list.Create();
                await using (vm.ConfigureAwait(true))
                {
                    await vm.InitializeAsync().ConfigureAwait(true);
                    vm.Navigation.IsCompactLayout = compact;
                    ConversationListView view = new() { DataContext = vm };
                    Window window = HeadlessWindows.Track(new Window { Width = compact ? 390 : 340, Height = 700, Content = view }).Themed();
                    window.Show();
                    try
                    {
                        HeadlessPump.Run(4);
                        await body(vm, view, window).ConfigureAwait(true);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }
}
