// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Contracts.Omnichannel.FollowUps;
using Nx.Shell.Platform;
using Nx.UI.Components.Behaviors;
using Nx.UI.Components.Views;
using Nx.UI.Components.Views.Customers;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Customers;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

/// <summary>The customers screen as a member uses it: the switch, the chips, the rows and what a row offers.</summary>
[Collection("Headless")]
public sealed class CustomerListViewHeadlessTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_minh = Guid.Parse("01930000-0000-7000-8000-00000000e302");
    private static readonly Guid s_minhRoom = Guid.Parse("01930000-0000-7000-8000-00000000e202");
    private static readonly Guid s_colleague = Guid.Parse("01930000-0000-7000-8000-00000000f109");

    private readonly FakeTimeProvider _time = new(s_now);
    private readonly FakeCustomerCareClient _care = new();
    private readonly LocalizationService _loc = new();

    [Fact]
    public Task TheSwitch_PutsTheCustomersInPlaceOfTheConversations() => this.RunAsync(320, async (vm, window, view) =>
    {
        Assert.True(Find<Border>(view, "CustomerViewSwitch").IsEffectivelyVisible);
        Assert.Equal("Hội thoại, Đã chọn", Name(view, "ConversationsViewButton"));
        Assert.Equal("Khách hàng", Name(view, "CustomersViewButton"));
        Assert.True(Find<ListBox>(view, "ConversationsListBox").IsEffectivelyVisible);

        Press(window, Find<Button>(view, "CustomersViewButton"));

        Assert.Equal("Khách hàng, Đã chọn", Name(view, "CustomersViewButton"));
        Assert.False(Find<ListBox>(view, "ConversationsListBox").IsEffectivelyVisible);
        Assert.False(Find<TextBox>(view, "SearchInput").IsEffectivelyVisible);
        Assert.True(Find<ListBox>(view, "CustomerListBox").IsEffectivelyVisible);

        Press(window, Find<Button>(view, "ConversationsViewButton"));

        Assert.True(Find<ListBox>(view, "ConversationsListBox").IsEffectivelyVisible);
        Assert.False(Find<CustomerListView>(view, "CustomerList").IsEffectivelyVisible);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task TheChipsAndTheRows_ShowTheirTexts_AndSayThem() => this.ShowAsync(320, async (vm, window, view) =>
    {
        Button[] chips = [.. Find<ItemsControl>(view, "CustomerChips").GetVisualDescendants().OfType<Button>()];
        Assert.Equal(
            ["Tất cả 3", "Quá hẹn 1", "Hôm nay 1", "Chưa hẹn 1"],
            chips.Select(static c => string.Join(' ', c.GetVisualDescendants().OfType<TextBlock>().Select(static t => t.Text))));
        Assert.Equal("Tất cả: 3 khách, Đã chọn", AutomationProperties.GetName(chips[0]));

        Press(window, chips[1]);
        Assert.Contains(this._care.Requests, static r => r.Request.Filter == Nx.Contracts.Omnichannel.Customers.CustomerListFilter.Overdue);

        ListBoxItem lan = Items(view)[0];
        Assert.Equal(["Lan", "Mới", "Gọi · Hôm nay 13:00"], Texts(lan, "CustomerName", "CustomerStep", "CustomerTask"));

        // The customer has an amount, and the row says it neither on screen nor to a screen reader.
        Assert.DoesNotContain(lan.GetVisualDescendants().OfType<TextBlock>(), static t => t.Text?.Contains("45.000.000", StringComparison.Ordinal) == true);
        string said = AutomationProperties.GetName(lan.GetVisualDescendants().OfType<Border>().First())!;
        Assert.Equal("Lan, Zalo, Mới, Gọi · Hôm nay 13:00, Giao cho Trần Bảo", said);

        TextBlock overdue = Find<TextBlock>(Items(view)[1], "CustomerTask");
        Assert.Contains("overdue", overdue.Classes);
        Assert.Contains("Quá hẹn", overdue.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("overdue", Find<TextBlock>(lan, "CustomerTask").Classes);
        Assert.True(Find<Control>(lan, "CustomerAssignee").IsEffectivelyVisible);
        Assert.False(Find<Control>(Items(view)[1], "CustomerAssignee").IsEffectivelyVisible);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task OnAPhone_ATapOpensTheConversation_AndBackReturnsToTheSamePlace() => this.ShowAsync(360, async (vm, window, view) =>
    {
        vm.Navigation.IsCompactLayout = true;
        Dispatcher.UIThread.RunJobs();

        Tap(window, Items(view)[2]);

        Assert.Equal(s_minhRoom, vm.Room.ActiveRoomId);
        Assert.True(vm.Navigation.IsMobileConversationOpen);
        Assert.Same(vm.Customers.Rows[2], vm.Customers.SelectedRow);

        vm.Navigation.IsMobileConversationOpen = false;
        Dispatcher.UIThread.RunJobs();

        Assert.True(Find<ListBox>(view, "CustomerListBox").IsEffectivelyVisible);
        Assert.Same(vm.Customers.Rows[2], Find<ListBox>(view, "CustomerListBox").SelectedItem);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task Enter_OpensTheFocusedRow() => this.ShowAsync(320, async (vm, window, view) =>
    {
        _ = Items(view)[2].Focus();

        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(s_minhRoom, vm.Room.ActiveRoomId);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task TheMenuKey_OffersTheTwoActionsOfTheTask_AndARowWithoutOneOffersNone() => this.ShowAsync(320, async (vm, window, view) =>
    {
        CustomerListView list = Find<CustomerListView>(view, "CustomerList");
        _ = Items(view)[2].Focus();
        window.KeyPressQwerty(PhysicalKey.ContextMenu, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.ContextMenu, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Null(list.RowMenu);

        _ = Items(view)[0].Focus();
        window.KeyPressQwerty(PhysicalKey.ContextMenu, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.ContextMenu, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.True(list.RowMenu!.IsOpen);
        MenuItem[] items = [.. list.RowMenu.Items.OfType<MenuItem>()];
        Assert.Equal(["Xong việc", "Dời hẹn"], items.Select(i => (string)i.Header!));

        items[1].Command!.Execute(items[1].CommandParameter);
        Dispatcher.UIThread.RunJobs();

        Assert.True(Find<Control>(list, "CustomerRescheduleDialog").IsEffectivelyVisible);
        Assert.Equal("Dời hẹn: Lan", Find<TextBlock>(list, "CustomerRescheduleTitle").Text);

        // Tab stays inside, in both directions.
        Control dialog = Find<Control>(list, "CustomerRescheduleDialog");
        foreach (RawInputModifiers modifiers in new[] { RawInputModifiers.None, RawInputModifiers.Shift })
        {
            for (int i = 0; i < 12; i++)
            {
                window.KeyPressQwerty(PhysicalKey.Tab, modifiers);
                window.KeyReleaseQwerty(PhysicalKey.Tab, modifiers);
                Dispatcher.UIThread.RunJobs();
                Visual focused = Assert.IsType<Visual>(window.FocusManager.GetFocusedElement(), exactMatch: false);
                Assert.Contains(dialog, focused.GetVisualAncestors());
            }
        }

        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.False(Find<Control>(list, "CustomerRescheduleDialog").IsEffectivelyVisible);

        items[0].Command!.Execute(items[0].CommandParameter);
        Dispatcher.UIThread.RunJobs();

        _ = Assert.Single(this._care.Calls, c => c.StartsWith("finish", StringComparison.Ordinal));
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task ARightClickAndALongPress_OpenTheSameMenu() => this.ShowAsync(320, async (vm, window, view) =>
    {
        CustomerListView list = Find<CustomerListView>(view, "CustomerList");
        ListBoxItem lan = Items(view)[0];
        Avalonia.Point centre = lan.TranslatePoint(new Avalonia.Point(lan.Bounds.Width / 2, lan.Bounds.Height / 2), window)!.Value;

        window.MouseDown(centre, MouseButton.Right);
        window.MouseUp(centre, MouseButton.Right);
        Dispatcher.UIThread.RunJobs();

        Assert.True(list.RowMenu!.IsOpen);
        Guid open = vm.Room.ActiveRoomId;
        ContextMenu first = list.RowMenu;
        first.Close();
        Dispatcher.UIThread.RunJobs();

        // Another conversation is open, so that opening this one would show.
        await vm.Customers.OpenCommand.ExecuteAsync(vm.Customers.Rows[2]).ConfigureAwait(true);
        Dispatcher.UIThread.RunJobs();
        open = vm.Room.ActiveRoomId;

        // A finger that stays down; the mouse stands in for it, as the headless platform has no touch.
        foreach (InputElement part in lan.GetVisualDescendants().OfType<InputElement>().Prepend(lan))
        {
            InputElement.SetIsHoldWithMouseEnabled(part, true);
        }

        window.MouseDown(centre, MouseButton.Left);
        for (int i = 0; i < 100 && ReferenceEquals(first, list.RowMenu); i++)
        {
            await Task.Delay(20).ConfigureAwait(true);
            Dispatcher.UIThread.RunJobs();
        }

        Assert.NotSame(first, list.RowMenu);
        Assert.True(list.RowMenu!.IsOpen);

        // The lift opens nothing, also when the menu is already gone.
        list.RowMenu.Close();
        Dispatcher.UIThread.RunJobs();
        window.MouseUp(centre, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        // Neither opens the conversation.
        Assert.Equal(open, vm.Room.ActiveRoomId);
    });

    [Fact]
    public Task FiveHundredRows_BuildOnlyWhatIsOnScreen_AndTheEndAsksForMore() => this.RunAsync(320, async (vm, window, view) =>
    {
        List<CustomerListEntry> many = [.. Enumerable.Range(0, 500).Select(i => Entry($"Khách {i}", Guid.CreateVersion7(), Guid.Empty))];
        this._care.Page = (_, after) => after is null
            ? new(OpStatus.Ok, many, many[^1].Key)
            : new(OpStatus.Ok, [], null);
        Press(window, Find<Button>(view, "CustomersViewButton"));

        Assert.Equal(500, vm.Customers.Rows.Count);
        Assert.InRange(Items(view).Length, 1, 40);

        ScrollViewer scroll = Find<ListBox>(view, "CustomerListBox").GetVisualDescendants().OfType<ScrollViewer>().First();
        for (int i = 0; i < 20; i++)
        {
            scroll.Offset = scroll.Offset.WithY(scroll.Extent.Height);
            Dispatcher.UIThread.RunJobs();
        }

        Assert.Contains(this._care.Requests, r => r.After is not null);
        Assert.InRange(Items(view).Length, 1, 40);

        // A read of the same customers leaves the list where the member had it.
        scroll.Offset = scroll.Offset.WithY(3000);
        Dispatcher.UIThread.RunJobs();
        this._care.Page = (_, _) => new(OpStatus.Ok, many, null);
        await vm.Customers.RetryCommand.ExecuteAsync(null).ConfigureAwait(true);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(3000, scroll.Offset.Y);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task AtTheListsOwnWidth_AllFourChipsAreInSight_AndTheChosenViewIsRaised() => this.ShowAsync(320, async (vm, window, view) =>
    {
        ScrollViewer chips = Find<ScrollViewer>(view, "CustomerChipScroll");
        Assert.True(chips.Extent.Width <= chips.Viewport.Width, $"{chips.Extent.Width} in {chips.Viewport.Width}");

        Border track = Find<Border>(view, "CustomerViewSwitch");
        Color chosen = Assert.IsType<ISolidColorBrush>(Find<Button>(view, "CustomersViewButton").Background, exactMatch: false).Color;
        Assert.NotEqual(Assert.IsType<ISolidColorBrush>(track.Background, exactMatch: false).Color, chosen);
        Assert.NotEqual(Colors.Transparent, chosen);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task OnAPhone_TheMineCheckBoxAndItsTextShareALine() => this.ShowAsync(390, async (vm, window, view) =>
    {
        vm.Navigation.IsCompactLayout = true;
        Dispatcher.UIThread.RunJobs();
        Press(window, Find<Button>(view, "CustomerFilterButton"));
        CheckBox mine = Assert.IsType<CheckBox>(((Flyout)Find<Button>(view, "CustomerFilterButton").Flyout!).Content is Control panel
            ? panel.GetLogicalDescendants().OfType<CheckBox>().Single()
            : null);
        TextBlock text = mine.GetVisualDescendants().OfType<TextBlock>().Single();
        Border box = mine.GetVisualDescendants().OfType<Border>().Single(static b => b.Name == "NormalRectangle");

        double textMiddle = text.TranslatePoint(new Avalonia.Point(0, text.Bounds.Height / 2), mine)!.Value.Y;
        double boxMiddle = box.TranslatePoint(new Avalonia.Point(0, box.Bounds.Height / 2), mine)!.Value.Y;
        Assert.Equal(boxMiddle, textMiddle, 2.0);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    // The app gives a view its workspace after it is built, and another one when the account is switched.
    [Fact]
    public Task TheEndOfTheList_FollowsTheWorkspaceTheViewIsGiven() => this.RunAsync(320, async (vm, window, view) =>
    {
        CustomerListView list = new();
        Window other = new() { Width = 320, Height = 600, Content = list };
        _ = other.Themed();
        other.Show();
        Dispatcher.UIThread.RunJobs();

        list.DataContext = vm;
        Dispatcher.UIThread.RunJobs();

        ScrollViewer scroll = Find<ListBox>(list, "CustomerListBox").GetVisualDescendants().OfType<ScrollViewer>().First();
        Assert.Same(vm.Customers.LoadMoreCommand, ScrollEndBehavior.GetCommand(scroll));
        other.Close();
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task TheSelectedRow_StaysSelected_WhenAReadMovesIt_AndTheListDoesNotJump() => this.RunAsync(320, async (vm, window, view) =>
    {
        List<CustomerListEntry> many = [.. Enumerable.Range(0, 60).Select(i => Entry($"Khách {i}", Guid.CreateVersion7(), Guid.Empty))];
        this._care.Page = (_, _) => new(OpStatus.Ok, many, null);
        Press(window, Find<Button>(view, "CustomersViewButton"));
        ListBox box = Find<ListBox>(view, "CustomerListBox");
        CustomerRowViewModel chosen = vm.Customers.Rows[12];
        vm.Customers.SelectedRow = chosen;
        Dispatcher.UIThread.RunJobs();
        ScrollViewer scroll = box.GetVisualDescendants().OfType<ScrollViewer>().First();
        scroll.Offset = scroll.Offset.WithY(0);
        Dispatcher.UIThread.RunJobs();

        int[] places = [50, 12, 40, 12];
        foreach (int to in places)
        {
            CustomerListEntry moved = many.Single(e => e.Name == "Khách 12");
            _ = many.Remove(moved);
            many.Insert(to, moved);
            await vm.Customers.RetryCommand.ExecuteAsync(null).ConfigureAwait(true);
            Dispatcher.UIThread.RunJobs();

            Assert.Same(chosen, vm.Customers.SelectedRow);
            Assert.Same(chosen, box.SelectedItem);
            Assert.Equal(0, scroll.Offset.Y);
        }

        // The keyboard still brings the row it reaches into sight.
        _ = Items(view)[0].Focus();
        for (int i = 0; i < 30; i++)
        {
            window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
        }

        Assert.True(scroll.Offset.Y > 0);
    });

    [Fact]
    public Task EachState_SaysWhatItIs() => this.RunAsync(320, async (vm, window, view) =>
    {
        this._care.Customers.Clear();
        Press(window, Find<Button>(view, "CustomersViewButton"));
        CustomerListView list = Find<CustomerListView>(view, "CustomerList");

        Assert.True(Find<TextBlock>(list, "CustomerEmpty").IsEffectivelyVisible);
        ViewPictures.Save(window, "desktop-empty");
        Assert.Equal("Mở hội thoại của khách rồi bấm Bắt đầu chăm sóc", Find<TextBlock>(list, "CustomerEmptyHint").Text);
        Assert.False(Find<Control>(list, "CustomerOfflineStrip").IsEffectivelyVisible);

        this._care.ListStatus = OpStatus.Unavailable;
        await vm.Customers.RetryCommand.ExecuteAsync(null).ConfigureAwait(true);
        Dispatcher.UIThread.RunJobs();
        Assert.True(Find<Control>(list, "CustomerOfflineStrip").IsEffectivelyVisible);

        this._care.ListStatus = OpStatus.Forbidden;
        Press(window, Find<Button>(list, "CustomerRetryButton"));
        Assert.True(Find<TextBlock>(list, "CustomerRefused").IsEffectivelyVisible);
        Assert.False(Find<Control>(list, "CustomerOfflineStrip").IsEffectivelyVisible);
    });

    // The offline showcase, and the pictures of the screen for a pull request.
    [Theory]
    [InlineData("desktop", 320, false)]
    [InlineData("phone390", 390, true)]
    public async Task TheShowcase_HasCustomersForEveryFilter(string device, int width, bool compact)
        => _ = await SharedHeadlessSession.Instance.Dispatch(async () =>
        {
            FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 29, 3, 0, 0, TimeSpan.Zero));
            WorkspaceViewModel vm = new(new ShowcaseWorkspaceSession(time), new UIDispatcher(), this._loc, new InMemoryFilePickerService(), time);
            await using (vm.ConfigureAwait(true))
            {
                vm.Navigation.IsCompactLayout = compact;
                await vm.InitializeAsync().ConfigureAwait(true);
                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                ConversationListView view = new() { DataContext = vm };
                Window window = new() { Width = width, Height = 640, Content = view };
                _ = window.Themed();
                Uri styles = new("avares://Nx.UI.Components/Themes/ControlStyles.axaml");
                window.Styles.Add(new StyleInclude(styles) { Source = styles });
                window.SetRenderScaling(2);
                window.Show();
                Dispatcher.UIThread.RunJobs();
                try
                {
                    Press(window, Find<Button>(view, "CustomersViewButton"));
                    Assert.Equal(["Tất cả 5", "Quá hẹn 2", "Hôm nay 1", "Chưa hẹn 1"], vm.Customers.Chips.Select(static c => $"{c.Label} {c.CountText}"));
                    Assert.Equal(5, vm.Customers.Rows.Count);
                    ViewPictures.Save(window, $"{device}-full");

                    Press(window, Find<ItemsControl>(view, "CustomerChips").GetVisualDescendants().OfType<Button>().ElementAt(1));
                    Assert.Equal(2, vm.Customers.Rows.Count);
                    ViewPictures.Save(window, $"{device}-overdue");

                    Press(window, Find<Button>(view, "CustomerFilterButton"));
                    ViewPictures.Save(window, $"{device}-filter-open");
                }
                finally
                {
                    window.Close();
                }
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(true);

    private static T Find<T>(Control root, string name)
        where T : Control
        => root.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    private static string? Name(Control root, string button) => AutomationProperties.GetName(Find<Button>(root, button));

    private static ListBoxItem[] Items(Control view)
        => [.. Find<ListBox>(view, "CustomerListBox").GetVisualDescendants().OfType<ListBoxItem>().OrderBy(static i => i.Bounds.Y)];

    private static string[] Texts(Control row, params string[] names) => [.. names.Select(n => Find<TextBlock>(row, n).Text!)];

    private static void Press(Window window, Button button)
    {
        _ = button.Focus();
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Tap(Window window, Control target)
    {
        Avalonia.Point at = target.TranslatePoint(new Avalonia.Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static Guid Room(Guid contact) => contact == s_minh ? s_minhRoom : ChannelVmFixture.Room;

    private static CustomerListEntry Entry(
        string name, Guid contact, Guid room, long? amount = null, DateTimeOffset? due = null, Guid assignee = default)
        => new(
            name,
            room,
            ChannelKind.ZaloPersonal,
            assignee == Guid.Empty ? [ChannelSessionFixture.Me] : [assignee],
            new CustomerDeal(contact, contact, FakeCustomerCareClient.New, string.Empty, amount, DealOutcome.Open, DealLostReason.None, null, 1),
            due is { } at ? new CustomerTask(contact, contact, room, FollowUpKind.Call, string.Empty, at, 1, null) : null,
            new CustomerListKey(contact, due is not null, due?.ToUnixTimeMilliseconds() ?? 0));

    // Shows the customer list with the three customers: one for today, one overdue, one without a task.
    private Task ShowAsync(double width, Func<WorkspaceViewModel, Window, Control, Task> test)
        => this.RunAsync(width, async (vm, window, view) =>
        {
            Press(window, Find<Button>(view, "CustomersViewButton"));
            await test(vm, window, view).ConfigureAwait(true);
        });

    private Task RunAsync(double width, Func<WorkspaceViewModel, Window, Control, Task> test)
        => SharedHeadlessSession.Instance.Dispatch(async () =>
        {
            this._care.Names[s_colleague] = "Trần Bảo";
            this._care.Customers.Add(Entry("Lan", ChannelVmFixture.Contact, ChannelVmFixture.Room, 45_000_000, s_now.AddHours(3), s_colleague));
            this._care.Customers.Add(Entry("Hoa", Guid.Parse("01930000-0000-7000-8000-00000000e303"), Guid.Empty, due: s_now.AddDays(-2)));
            this._care.Customers.Add(Entry("Minh", s_minh, s_minhRoom));
            this._care.Tasks.Add(this._care.Customers[0].Task!);

            IWorkspaceSession session = ChannelVmFixture.CreateSession(
                OmnichannelPermissionSet.Create([OmnichannelPermissions.Read, OmnichannelPermissions.Handle]), withConnection: true);
            IReadOnlyList<ConversationRoomItem> rooms =
            [
                .. new[] { (ChannelVmFixture.Contact, "Lan"), (s_minh, "Minh") }.Select(c => new ConversationRoomItem
                {
                    RoomId = Room(c.Item1),
                    Section = WorkspaceSection.Omnichannel,
                    Kind = ConversationKind.ExternalCustomer,
                    ExternalChannel = ChannelKind.ZaloPersonal,
                    Title = c.Item2,
                    ChannelContactId = c.Item1,
                    LastSeq = 1,
                    LastActivityAtUtc = s_now,
                }),
            ];
            _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
            _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
            _ = session.MakeOmnichannelConversationKnownAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(call => Task.FromResult(
                rooms.FirstOrDefault(r => r.RoomId == call.Arg<Guid>()) is { } found
                    ? (Nx.Contracts.Common.OpStatus.Ok, (ConversationRoomItem?)found)
                    : (Nx.Contracts.Common.OpStatus.NotFound, null)));
            _ = session.CustomerCareClient.Returns(this._care);
            WorkspaceViewModel vm = new(session, new UIDispatcher(), this._loc, new InMemoryFilePickerService(), this._time);
            await using (vm.ConfigureAwait(true))
            {
                await vm.InitializeAsync().ConfigureAwait(true);
                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                ConversationListView view = new() { DataContext = vm };
                Window window = new() { Width = width, Height = 700, Content = view };
                _ = window.Themed();
                window.Show();
                Dispatcher.UIThread.RunJobs();
                try
                {
                    await test(vm, window, view).ConfigureAwait(true);
                }
                finally
                {
                    window.Close();
                }
            }

            return true;
        }, CancellationToken.None);
}
