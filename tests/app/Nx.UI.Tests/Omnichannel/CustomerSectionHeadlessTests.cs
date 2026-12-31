// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Contracts.Omnichannel.FollowUps;
using Nx.Shell.Platform;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Views.Customers;
using Nx.UI.Components.Views.Details;
using Nx.UI.Components.Views.Workspace;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Common;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Customers;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

/// <summary>The customers section as a member uses it: the list, the board, the record and what a card offers.</summary>
[Collection("Headless")]
public sealed class CustomerSectionHeadlessTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_minh = Guid.Parse("01930000-0000-7000-8000-00000000e302");
    private static readonly Guid s_minhRoom = Guid.Parse("01930000-0000-7000-8000-00000000e202");
    private static readonly Guid s_colleague = Guid.Parse("01930000-0000-7000-8000-00000000f109");

    private readonly FakeTimeProvider _time = new(s_now);
    private readonly FakeCustomerCareClient _care = new();
    private readonly LocalizationService _loc = new();

    // Set by a test that wants the customers to have a number that others have too.
    private string _phone = string.Empty;
    private PhoneDuplicateItem[] _sameNumber = [];
    private IWorkspaceSession? _session;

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
    public Task OnAPhone_ATapOpensTheRecordAsAPage_AndClosingItReturnsToTheSamePlace() => this.ShowAsync(360, async (vm, window, view) =>
    {
        vm.Navigation.IsCompactLayout = true;
        vm.Customers.ShowListCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Tap(window, Items(view)[2]);

        Assert.Equal(s_minh, vm.Customers.Record.ContactId);
        CustomerRecordView record = view.GetVisualDescendants().OfType<CustomerRecordView>().Single();
        Assert.True(record.IsEffectivelyVisible);
        Assert.Equal(view.Bounds.Width, record.Bounds.Width);
        Assert.False(Find<Panel>(view, "CustomerMain").IsEffectivelyVisible);
        Assert.False(Find<Button>(record, "CustomerRecordCloseButton").IsEffectivelyVisible);
        Assert.True(Find<Button>(record, "CustomerRecordBackButton").Bounds.Height >= 44);
        Assert.True(Find<Button>(record, "CustomerMessageButton").Bounds.Height >= 44);

        Press(window, Find<Button>(record, "CustomerRecordBackButton"));

        Assert.False(vm.Customers.Record.IsOpen);
        Assert.False(record.IsEffectivelyVisible);
        Assert.True(Find<Panel>(view, "CustomerMain").IsEffectivelyVisible);
        Assert.Equal(3, Items(view).Length);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task OnADesktop_TheRecordStandsBesideTheList_WithTheWholeCard() => this.ShowAsync(1100, async (vm, window, view) =>
    {
        Tap(window, Items(view)[0]);

        CustomerRecordView record = view.GetVisualDescendants().OfType<CustomerRecordView>().Single();
        Assert.True(record.IsEffectivelyVisible);
        Assert.True(Find<Panel>(view, "CustomerMain").IsEffectivelyVisible);
        Assert.Equal(360, record.Bounds.Width);
        Assert.Equal("Lan", Find<TextBlock>(record, "CustomerRecordName").Text);
        Assert.True(Find<Control>(record, "CustomerRecordIdentity").IsEffectivelyVisible);
        Assert.True(Find<Control>(record, "CustomerRecordPanels").IsEffectivelyVisible);
        Assert.True(Find<Control>(record, "CareBody").IsEffectivelyVisible);
        Assert.False(Find<Control>(record, "CustomerRecordNoConversation").IsEffectivelyVisible);
        Assert.Equal("Đóng hồ sơ", AutomationProperties.GetName(Find<Button>(record, "CustomerRecordCloseButton")));
        Assert.Equal("Nhắn tin", AutomationProperties.GetName(Find<Button>(record, "CustomerMessageButton")));

        Press(window, Find<Button>(record, "CustomerMessageButton"));

        Assert.Equal(WorkspaceSection.Omnichannel, vm.Navigation.ActiveSection);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Theory]
    [InlineData("desktop", 1100, false)]
    [InlineData("phone390", 390, true)]
    public Task TheRecord_SaysTheSameNumber_AndItsButtonOpensTheMergePanelThere(string device, int width, bool compact)
    {
        this._phone = "0900000123";
        this._sameNumber =
        [
            new(s_minh, "Nguyễn Thị Hồng Nhung (phụ huynh bé An)", s_minhRoom, Guid.CreateVersion7(), ChannelKind.FacebookPage),
            new(Guid.CreateVersion7(), "Trần Văn Bình", Guid.CreateVersion7(), Guid.CreateVersion7(), ChannelKind.ZaloPersonal),
        ];
        return this.ShowAsync(width, async (vm, window, view) =>
        {
            // The record is not the details pane: whether that one is open says nothing here.
            vm.Navigation.IsDetailsPaneOpen = false;
            vm.Navigation.IsCompactLayout = compact;
            vm.Customers.ShowListCommand.Execute(null);
            window.SetRenderScaling(2);
            Uri styles = new("avares://Nx.UI.Components/Themes/ControlStyles.axaml");
            window.Styles.Add(new StyleInclude(styles) { Source = styles });
            Dispatcher.UIThread.RunJobs();

            Tap(window, Items(view)[0]);
            CustomerRecordView record = view.GetVisualDescendants().OfType<CustomerRecordView>().Single();
            PhoneDuplicateLineView line = record.GetVisualDescendants().OfType<PhoneDuplicateLineView>().Single();
            Button merge = Find<Button>(line, "PhoneDuplicateMergeButton");
            line.BringIntoView();
            Dispatcher.UIThread.RunJobs();

            Assert.True(merge.IsEffectivelyVisible);
            Assert.Equal("Trùng số với 2 khách", Find<TextBlock>(line, "PhoneDuplicateCountText").Text);
            Assert.True(!compact || merge.Bounds.Height >= 44);
            Assert.True(Find<Border>(merge, "PhoneDuplicateMergePill").Bounds.Height < 34);
            ViewPictures.Save(window, $"{device}-record-hint");

            Press(window, merge);
            Dispatcher.UIThread.RunJobs();

            Border panel = Find<Border>(record, "CustomerMergePanel");
            Assert.True(panel.IsEffectivelyVisible);
            Assert.Equal(2, panel.GetVisualDescendants().OfType<CheckBox>().Count(static c => c.IsChecked == true));
            ScrollViewer scroll = Find<ScrollViewer>(record, "CustomerRecordScroll");
            double top = panel.TranslatePoint(default, scroll)!.Value.Y;
            Assert.True(top >= -1 && top < scroll.Bounds.Height - 44, $"panel top {top} of {scroll.Bounds.Height}");
            ViewPictures.Save(window, $"{device}-record-merge");

            // Each time the record comes on screen the question is asked: opened again, and come back to.
            vm.CustomerInfo.OmnichannelMerge.CancelMergeCustomersCommand.Execute(null);
            // Closed with its button, as a member does: two presses on one card with none between are a double tap.
            Tap(window, Find<Button>(record, compact ? "CustomerRecordBackButton" : "CustomerRecordCloseButton"));
            Assert.False(vm.Customers.Record.IsOpen);
            this._session!.ClearReceivedCalls();
            Tap(window, Items(view)[0]);
            Assert.True(vm.Customers.Record.IsOpen);
            _ = this._session!.Received().ListPhoneDuplicatesAsync(ChannelVmFixture.Contact, Arg.Any<CancellationToken>());

            vm.Navigation.IsMobileDetailsOpen = false;
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            vm.Navigation.IsDetailsPaneOpen = false;
            Dispatcher.UIThread.RunJobs();
            this._session!.ClearReceivedCalls();
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Crm).ConfigureAwait(true);
            Dispatcher.UIThread.RunJobs();
            _ = this._session!.Received().ListPhoneDuplicatesAsync(ChannelVmFixture.Contact, Arg.Any<CancellationToken>());
            await Task.CompletedTask.ConfigureAwait(true);
        });
    }

    [Fact]
    public Task TheNameOnTheRecordsLine_OpensThatConversationInTheInbox()
    {
        this._phone = "0900000123";
        this._sameNumber = [new(s_minh, "Minh", s_minhRoom, Guid.CreateVersion7(), ChannelKind.ZaloPersonal)];
        return this.ShowAsync(1100, async (vm, window, view) =>
        {
            Tap(window, Items(view)[0]);
            PhoneDuplicateLineView line = view.GetVisualDescendants().OfType<PhoneDuplicateLineView>().Single();

            Press(window, Find<Button>(line, "PhoneDuplicateOpenButton"));
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(WorkspaceSection.Omnichannel, vm.Navigation.ActiveSection);
            Assert.Equal(s_minhRoom, vm.Room.ActiveRoomId);
            await Task.CompletedTask.ConfigureAwait(true);
        });
    }

    [Fact]
    public Task Enter_OpensTheFocusedRow() => this.ShowAsync(320, async (vm, window, view) =>
    {
        _ = Items(view)[2].Focus();

        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(s_minh, vm.Customers.Record.ContactId);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task TheMenuKey_OffersTheTwoActionsOfTheTask_AndARowWithoutOneOffersNone() => this.ShowAsync(320, async (vm, window, view) =>
    {
        CustomerColumnView list = Find<CustomerColumnView>(view, "CustomerListColumn");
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

        Assert.True(Find<Control>(view, "CustomerRescheduleDialog").IsEffectivelyVisible);
        Assert.Equal("Dời hẹn: Lan", Find<TextBlock>(view, "CustomerRescheduleTitle").Text);

        // Tab stays inside, in both directions.
        Control dialog = Find<Control>(view, "CustomerRescheduleDialog");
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

        Assert.False(Find<Control>(view, "CustomerRescheduleDialog").IsEffectivelyVisible);

        items[0].Command!.Execute(items[0].CommandParameter);
        Dispatcher.UIThread.RunJobs();

        _ = Assert.Single(this._care.Calls, c => c.StartsWith("finish", StringComparison.Ordinal));
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task ARightClickAndALongPress_OpenTheSameMenu() => this.ShowAsync(320, async (vm, window, view) =>
    {
        CustomerColumnView list = Find<CustomerColumnView>(view, "CustomerListColumn");
        ListBoxItem lan = Items(view)[0];
        Avalonia.Point centre = lan.TranslatePoint(new Avalonia.Point(lan.Bounds.Width / 2, lan.Bounds.Height / 2), window)!.Value;

        window.MouseDown(centre, MouseButton.Right);
        window.MouseUp(centre, MouseButton.Right);
        Dispatcher.UIThread.RunJobs();

        Assert.True(list.RowMenu!.IsOpen);
        ContextMenu first = list.RowMenu;
        first.Close();
        Dispatcher.UIThread.RunJobs();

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
        // Neither opens the record.
        Assert.False(vm.Customers.Record.IsOpen);
    });

    [Fact]
    public Task FiveHundredRows_BuildOnlyWhatIsOnScreen_AndTheEndAsksForMore() => this.RunAsync(320, async (vm, window, view) =>
    {
        List<CustomerListEntry> many = [.. Enumerable.Range(0, 500).Select(i => Entry($"Khách {i}", Guid.CreateVersion7(), Guid.Empty))];
        this._care.Page = (_, after) => after is null
            ? new(OpStatus.Ok, many, many[^1].Key)
            : new(OpStatus.Ok, [], null);
        Open(vm, list: true);

        Assert.Equal(500, vm.Customers.Rows.Count);
        Assert.InRange(Items(view).Length, 1, 40);

        ScrollViewer scroll = Cards(view).GetVisualDescendants().OfType<ScrollViewer>().First();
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
    public Task At320_AllFourChipsAreInSight_AndTheChosenViewIsRaised() => this.ShowAsync(320, async (vm, window, view) =>
    {
        ScrollViewer chips = Find<ScrollViewer>(view, "CustomerChipScroll");
        Assert.True(chips.Extent.Width <= chips.Viewport.Width, $"{chips.Extent.Width} in {chips.Viewport.Width}");

        Button chosen = Find<Button>(view, "ListViewButton");
        Assert.Equal("Danh sách, Đã chọn", AutomationProperties.GetName(chosen));
        Assert.Equal("Bảng", AutomationProperties.GetName(Find<Button>(view, "BoardViewButton")));
        Color raised = Assert.IsType<ISolidColorBrush>(chosen.Background, exactMatch: false).Color;
        Assert.NotEqual(Colors.Transparent, raised);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task OnAPhone_TheMineCheckBoxAndItsTextShareALine() => this.ShowAsync(390, async (vm, window, view) =>
    {
        vm.Navigation.IsCompactLayout = true;
        Dispatcher.UIThread.RunJobs();
        Button filter = Find<Button>(view, "CustomerFilterButton");
        Assert.Null(filter.Flyout);
        Press(window, filter);
        Assert.True(vm.FilterSheet.IsCustomerSteps);
        CheckBox mine = PhoneSheet.Show(vm).GetVisualDescendants().OfType<CheckBox>().Single(static c => c.IsEffectivelyVisible);
        TextBlock text = mine.GetVisualDescendants().OfType<TextBlock>().Single();
        Border box = mine.GetVisualDescendants().OfType<Border>().Single(static b => b.Name == "NormalRectangle");

        double textMiddle = text.TranslatePoint(new Avalonia.Point(0, text.Bounds.Height / 2), mine)!.Value.Y;
        double boxMiddle = box.TranslatePoint(new Avalonia.Point(0, box.Bounds.Height / 2), mine)!.Value.Y;
        Assert.Equal(boxMiddle, textMiddle, 2.0);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task AReadThatMovesACard_DoesNotMoveTheList() => this.RunAsync(320, async (vm, window, view) =>
    {
        List<CustomerListEntry> many = [.. Enumerable.Range(0, 60).Select(i => Entry($"Khách {i}", Guid.CreateVersion7(), Guid.Empty))];
        this._care.Page = (_, _) => new(OpStatus.Ok, many, null);
        Open(vm, list: true);
        ScrollViewer scroll = Cards(view).GetVisualDescendants().OfType<ScrollViewer>().First();

        int[] places = [50, 12, 40, 12];
        foreach (int to in places)
        {
            CustomerListEntry moved = many.Single(e => e.Name == "Khách 12");
            _ = many.Remove(moved);
            many.Insert(to, moved);
            await vm.Customers.RetryCommand.ExecuteAsync(null).ConfigureAwait(true);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(0, scroll.Offset.Y);
        }

        // The keyboard still brings the card it reaches into sight.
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
        Open(vm, list: true);
        Control list = view;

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

    [Fact]
    public Task TheBoard_HasAColumnForEachStep_WithItsCards() => this.RunAsync(1100, async (vm, window, view) =>
    {
        this.WithDeals();
        Open(vm, list: false);

        CustomerColumnView[] columns = Columns(view);
        Assert.Equal(["Mới", "Báo giá"], columns.Select(static c => Find<TextBlock>(c, "ColumnName").Text!));
        Assert.Equal(["Lan", "Hoa", "Minh"], Names(columns[0]));
        Assert.Empty(Names(columns[1]));
        Assert.True(Find<Control>(columns[0], "ColumnHeader").IsEffectivelyVisible);
        Assert.False(Card(columns[0], "Lan").GetVisualDescendants().OfType<TextBlock>().Single(static t => t.Name == "CustomerStep").IsEffectivelyVisible);
        Assert.DoesNotContain(view.GetVisualDescendants().OfType<TextBlock>(), static t => t.Text?.Contains("45.000.000", StringComparison.Ordinal) == true);
        ViewPictures.Save(window, "desktop-board");
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task ACardDraggedToAnotherColumn_MovesThere_AndOpensNothing() => this.RunAsync(1100, async (vm, window, view) =>
    {
        this.WithDeals();
        Open(vm, list: false);
        CustomerColumnView[] columns = Columns(view);
        Avalonia.Point from = Centre(Card(columns[0], "Minh"), window);
        Avalonia.Point to = Centre(columns[1], window);

        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(from + new Avalonia.Point(20, 0), RawInputModifiers.LeftMouseButton);
        window.MouseMove(to, RawInputModifiers.LeftMouseButton);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("drop", Find<Border>(columns[1], "ColumnFrame").Classes);
        window.MouseUp(to, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        _ = Assert.Single(this._care.Calls, c => c.StartsWith($"move 1 {FakeCustomerCareClient.Quoting}", StringComparison.Ordinal));
        Assert.Equal(["Minh"], Names(columns[1]));
        Assert.DoesNotContain("drop", Find<Border>(columns[1], "ColumnFrame").Classes);
        Assert.False(vm.Customers.Record.IsOpen);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task ACardDroppedOnItsOwnColumn_StaysAndNothingIsSent() => this.RunAsync(1100, async (vm, window, view) =>
    {
        this.WithDeals();
        Open(vm, list: false);
        CustomerColumnView[] columns = Columns(view);
        Avalonia.Point from = Centre(Card(columns[0], "Minh"), window);

        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(from + new Avalonia.Point(0, -30), RawInputModifiers.LeftMouseButton);
        window.MouseUp(from + new Avalonia.Point(0, -30), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        Assert.DoesNotContain(this._care.Calls, c => c.StartsWith("move", StringComparison.Ordinal));
        Assert.False(vm.Customers.Record.IsOpen);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task ControlAndAnArrow_MoveTheFocusedCard_AndTheFocusGoesWithIt() => this.RunAsync(1100, async (vm, window, view) =>
    {
        this.WithDeals();
        Open(vm, list: false);
        CustomerColumnView[] columns = Columns(view);
        _ = Card(columns[0], "Minh").GetVisualAncestors().OfType<ListBoxItem>().First().Focus();

        window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.Control);
        window.KeyReleaseQwerty(PhysicalKey.ArrowRight, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["Minh"], Names(columns[1]));
        ListBoxItem focused = Assert.IsType<ListBoxItem>(window.FocusManager.GetFocusedElement());
        Assert.Equal("Minh", Assert.IsType<CustomerRowViewModel>(focused.DataContext).Name);

        window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.Control);
        window.KeyReleaseQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();

        Assert.Empty(Names(columns[1]));
        Assert.Equal(2, this._care.Calls.Count(c => c.StartsWith("move", StringComparison.Ordinal)));
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task TheMenuOfACard_OffersTheOtherSteps() => this.RunAsync(1100, async (vm, window, view) =>
    {
        this.WithDeals();
        Open(vm, list: false);
        CustomerColumnView[] columns = Columns(view);
        _ = Card(columns[0], "Minh").GetVisualAncestors().OfType<ListBoxItem>().First().Focus();

        window.KeyPressQwerty(PhysicalKey.ContextMenu, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.ContextMenu, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        MenuItem[] entries = [.. columns[0].RowMenu!.Items.OfType<MenuItem>()];
        Assert.Equal(["Chuyển sang Báo giá", "Chuyển sang Có đơn", "Chuyển sang Không mua"], entries.Select(static e => e.Header));
        MenuItem entry = entries[0];
        entry.Command!.Execute(entry.CommandParameter);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["Minh"], Names(columns[1]));
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task OnAPhone_TheBoardShowsOneStep_WithTheStepsInALine() => this.RunAsync(390, async (vm, window, view) =>
    {
        this.WithDeals();
        vm.Navigation.IsCompactLayout = true;
        Open(vm, list: false);

        Button[] steps = [.. Find<ItemsControl>(view, "CustomerStepLine").GetVisualDescendants().OfType<Button>()];
        Assert.Equal(["Mới: 2 khách, Đã chọn", "Báo giá: 0 khách", "Có đơn: 0 khách, 30 ngày qua", "Không mua: 0 khách, 30 ngày qua"],
            steps.Select(AutomationProperties.GetName));
        Assert.All(steps, static b => Assert.True(b.Bounds.Height >= 44));
        CustomerColumnView column = Find<CustomerColumnView>(view, "CustomerStepColumn");
        Assert.True(column.IsEffectivelyVisible);
        Assert.Equal(["Lan", "Hoa", "Minh"], Names(column));
        Assert.False(Find<ScrollViewer>(view, "CustomerBoard").IsEffectivelyVisible);
        ViewPictures.Save(window, "phone390-step");

        Press(window, steps[1]);

        Assert.Empty(Names(column));
        Assert.Equal("Báo giá", Find<TextBlock>(column, "ColumnName").Text);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    // The CRM screens on a phone: what a finger must reach, and what a narrow row may cut.
    private const string LongPipeline = "Bán hàng trực tuyến miền Nam";

    // Set by a test whose record shows the number the book holds.
    private Fixtures.FakeCustomerBook? _book;

    [Fact]
    public Task ARowOfAPhone_TrimsThePipelineBeforeTheStep() => this.RunAsync(360, async (vm, window, view) =>
    {
        this.WithPhoneStyles(window);
        this.Ship(Warranty(LongPipeline));
        for (int i = 0; i < this._care.Customers.Count; i++)
        {
            this._care.Customers[i] = this._care.Customers[i] with { Deal = this._care.Customers[i].Deal! with { StageId = s_received } };
        }

        this.WithDeals();
        vm.Navigation.IsCompactLayout = true;
        Open(vm, list: true);
        await UntilShown(() => Items(view).Length == 3).ConfigureAwait(true);

        foreach (ListBoxItem item in Items(view))
        {
            TextBlock step = Find<TextBlock>(item, "CustomerStep");
            Assert.False(Cut(step), "The step is cut while the pipeline name can still give way.");
        }

        Assert.Contains(Items(view), item => Cut(Find<TextBlock>(item, "CustomerStepPipeline"))
            || Find<TextBlock>(item, "CustomerStepPipeline").Bounds.Width == 0);

        // With room to spare neither is cut.
        window.Width = 700;
        Dispatcher.UIThread.RunJobs();
        Assert.All(Items(view), item => Assert.False(Cut(Find<TextBlock>(item, "CustomerStepPipeline"))));
    });

    [Theory]
    [InlineData(320, AppLocale.Vietnamese)]
    [InlineData(320, AppLocale.English)]
    [InlineData(360, AppLocale.Vietnamese)]
    [InlineData(390, AppLocale.English)]
    public Task TheHeadOfAPhone_FitsWithThreeDigitCounts(int width, AppLocale locale) => this.RunAsync(width, async (vm, window, view) =>
    {
        this.WithPhoneStyles(window);
        this._loc.Locale = locale;
        this.WithDeals();
        this._care.Totals = new(Nx.Contracts.Common.OpStatus.Ok, 888, 888, 888, 888, [new(Fixtures.FakeCustomerCareClient.New, 888, 7_000_000)]);
        vm.Navigation.IsCompactLayout = true;
        Open(vm, list: true);
        await Task.CompletedTask.ConfigureAwait(true);

        Grid head = Find<Grid>(view, "CustomerHead");
        TextBlock[] texts = [.. head.GetVisualDescendants().OfType<TextBlock>().Where(static t => t.IsEffectivelyVisible && t.Text?.Length > 0)];
        Assert.All(texts, t => Assert.False(Cut(t), $"'{t.Text}' is cut at {width}."));
        Assert.All(texts, static t => Assert.True(t.FontSize >= 12 || t.Classes.Contains("count")));
        Assert.All(
            head.GetVisualDescendants().OfType<Button>().Where(static b => b.IsEffectivelyVisible),
            b =>
            {
                Assert.True(b.Bounds.Height >= 44 && b.Bounds.Width >= 44, $"{AutomationProperties.GetName(b)} is {b.Bounds.Size}.");
                Assert.True(b.TranslatePoint(new Point(b.Bounds.Width, 0), window)!.Value.X <= width);
            });
    });

    [Theory]
    [InlineData(320, AppLocale.Vietnamese)]
    [InlineData(360, AppLocale.English)]
    [InlineData(390, AppLocale.Vietnamese)]
    public Task TheRecordOfAPhone_PutsTheTaskFirst_AndCopiesTheNumberWithOneTouch(int width, AppLocale locale)
    {
        this._book = new();
        return this.ShowAsync(width, async (vm, window, view) =>
        {
            this.WithPhoneStyles(window);
            this._loc.Locale = locale;
            this.WithDeals();
            this._care.Tasks.Add(this._care.Customers[1].Task!);
            vm.Navigation.IsCompactLayout = true;
            Open(vm, list: true);
            this.OpenRecordOfHoa(window, view);
            CustomerRecordView record = view.GetVisualDescendants().OfType<CustomerRecordView>().Single();
            await UntilShown(() => record.GetVisualDescendants().OfType<Grid>().Any(static g => g.Name == "CareTaskRow" && g.IsEffectivelyVisible)
                && Find<Border>(record, "CustomerRecordPhoneRow").IsEffectivelyVisible).ConfigureAwait(true);

            Border row = Find<Border>(record, "CustomerRecordPhoneRow");
            Control line = row.Child!;
            Assert.Equal(48, line.Bounds.Height);
            Button copy = Find<Button>(record, "CustomerRecordPhoneCopy");
            Assert.True(copy.Bounds is { Width: >= 44, Height: >= 44 }, copy.Bounds.ToString());
            Assert.Equal(this._loc.Get("CustomerCopyPhone"), AutomationProperties.GetName(copy));
            Assert.DoesNotContain("0900", AutomationProperties.GetName(copy), StringComparison.Ordinal);
            Assert.DoesNotContain("0900", ToolTip.GetTip(copy)?.ToString() ?? string.Empty, StringComparison.Ordinal);
            Assert.True(Find<TextBlock>(record, "CustomerRecordPhone").FontSize >= 12);

            Press(window, copy);

            string? copied = await window.Clipboard!.TryGetTextAsync().ConfigureAwait(true);
            Assert.Equal("0900000123", copied);

            // The number comes first, then the next task, above the steps and the details.
            Control task = Find<Grid>(record, "CareTaskRow");
            Assert.True(Top(row, window) < Top(task, window));
            Assert.True(Top(task, window) < Top(Find<ItemsControl>(record, "CareSteps"), window));
            Assert.True(Top(task, window) < Top(Find<Control>(record, "CustomerRecordDetails"), window));

            Button finish = task.GetVisualDescendants().OfType<Button>()
                .Single(b => AutomationProperties.GetName(b) == this._loc.Get("CareTaskDone"));
            TextBlock word = Find<TextBlock>(finish, "CareFinishTaskText");
            Assert.True(word.IsEffectivelyVisible);
            Assert.Equal(this._loc.Get("CareTaskDoneShort"), word.Text);
            Assert.False(Cut(word));
            Assert.True(finish.Bounds is { Width: >= 44, Height: >= 44 }, finish.Bounds.ToString());
            Button won = Find<Button>(record, "CareWonButton");
            Assert.Contains("primary", won.Classes);
            Assert.True(won.Bounds.Height >= 44);
            Assert.All(
                record.GetVisualDescendants().OfType<CustomerCareCardView>().Single().GetVisualDescendants().OfType<TextBlock>()
                    .Where(static t => t.IsEffectivelyVisible && t.Text?.Length > 0),
                static t => Assert.True(t.FontSize >= 12, $"'{t.Text}' is {t.FontSize}."));
        });
    }

    [Fact]
    public Task TheRecordOfADesktop_KeepsItsOrderAndItsIcon()
    {
        this._book = new();
        return this.ShowAsync(1100, async (vm, window, view) =>
        {
            this.WithDeals();
            this._care.Tasks.Add(this._care.Customers[1].Task!);
            Open(vm, list: true);
            this.OpenRecordOfHoa(window, view);
            CustomerRecordView record = view.GetVisualDescendants().OfType<CustomerRecordView>().Single();
            await UntilShown(() => record.GetVisualDescendants().OfType<Grid>().Any(static g => g.Name == "CareTaskRow" && g.IsEffectivelyVisible))
                .ConfigureAwait(true);

            Assert.False(Find<Button>(record, "CustomerRecordPhoneCopy").IsEffectivelyVisible);
            Assert.True(Top(Find<Control>(record, "CustomerRecordDetails"), window) < Top(Find<Grid>(record, "CareTaskRow"), window));
            Assert.True(Top(Find<ItemsControl>(record, "CareSteps"), window) < Top(Find<Grid>(record, "CareTaskRow"), window));
            Assert.False(Find<TextBlock>(record, "CareFinishTaskText").IsEffectivelyVisible);
            Assert.DoesNotContain("primary", Find<Button>(record, "CareWonButton").Classes);
        });
    }

    [Theory]
    [InlineData(320, AppLocale.English)]
    [InlineData(360, AppLocale.Vietnamese)]
    [InlineData(390, AppLocale.English)]
    public Task AStepOfAPhone_IsOneLine_AndOpensToAllItsSettings(int width, AppLocale locale)
    {
        this._ownsPipelines = true;
        return this.RunAsync(width, async (vm, window, view) =>
        {
            this.WithPhoneStyles(window);
            this._loc.Locale = locale;
            this.Ship(Warranty(owner: ChannelSessionFixture.Me));
            vm.Navigation.IsCompactLayout = true;
            Open(vm, list: true);
            vm.Customers.Pipelines.OpenCommand.Execute(null);
            vm.Customers.Pipelines.EditCommand.Execute(vm.Customers.Pipelines.Items[0]);
            Dispatcher.UIThread.RunJobs();
            CustomerPipelinesView page = view.GetVisualDescendants().OfType<CustomerPipelinesView>().Single();
            Grid[] heads = [.. page.GetVisualDescendants().OfType<Grid>().Where(static g => g.Classes.Contains("stepHead"))];
            Assert.Equal(2, heads.Length);
            Assert.All(heads, static g => Assert.Equal(56, ((Control)g.Parent!).Bounds.Height));
            Assert.DoesNotContain(Shown<Button>(page), static b => b.Classes.Contains("swatch"));

            Button toggle = heads[0].GetVisualDescendants().OfType<Button>().Single(static b => b.Classes.Contains("stepToggle"));
            Assert.True(toggle.Bounds is { Width: >= 44, Height: >= 44 }, toggle.Bounds.ToString());
            Press(window, toggle);

            StackPanel stepLine = (StackPanel)heads[0].Parent!;
            Button[] swatches = [.. Shown<Button>(stepLine).Where(static b => b.Classes.Contains("swatch"))];
            Assert.True(swatches.Length >= 8);
            Assert.All(swatches, b => Assert.NotEmpty(AutomationProperties.GetName(b)!));
            _ = Assert.Single(Shown<TextBox>(stepLine));
            Button[] buttons = [.. Shown<Button>(stepLine)];
            Assert.All(buttons, b =>
            {
                Assert.True(b.Bounds is { Width: >= 44, Height: >= 44 }, $"{AutomationProperties.GetName(b)} is {b.Bounds.Size}.");
                Assert.True(b.TranslatePoint(new Point(b.Bounds.Width, 0), window)!.Value.X <= width);
            });
            Assert.All(
                Shown<TextBlock>(stepLine).Where(static t => t.Text?.Length > 0),
                static t => Assert.True(t.FontSize >= 12, $"'{t.Text}' is {t.FontSize}."));
            // Order, archive and rename are all still there beside the colours.
            Assert.True(buttons.Length >= swatches.Length + 4, $"{buttons.Length} buttons for {swatches.Length} colours.");

            // Another step opened closes this one.
            Press(window, heads[1].GetVisualDescendants().OfType<Button>().Single(static b => b.Classes.Contains("stepToggle")));
            Assert.DoesNotContain(Shown<Button>(stepLine), static b => b.Classes.Contains("swatch"));
            await Task.CompletedTask.ConfigureAwait(true);
        });
    }

    // Hoa has no conversation, so the record shows the number.
    private void OpenRecordOfHoa(Window window, Control view)
        => Tap(window, Items(view).Single(static i => ((CustomerRowViewModel)i.DataContext!).Name == "Hoa"));

    // The head row of a list is cut where its text no longer fits.
    private static bool Cut(TextBlock text) => text.TextLayout.TextLines.Any(static l => l.HasCollapsed);

    private static double Top(Control control, Window window) => control.TranslatePoint(default, window)!.Value.Y;

    private static T[] Shown<T>(Control root)
        where T : Control
        => [.. root.GetVisualDescendants().OfType<T>().Where(static c => c.IsEffectivelyVisible)];

    private void WithPhoneStyles(Window window)
    {
        Uri styles = new("avares://Nx.UI.Components/Themes/ControlStyles.axaml");
        window.Styles.Add(new StyleInclude(styles) { Source = styles });
        Dispatcher.UIThread.RunJobs();
    }

    [Fact]
    public Task TwoHundredCardsInAColumn_BuildOnlyWhatIsOnScreen() => this.RunAsync(1100, async (vm, window, view) =>
    {
        List<CustomerListEntry> many = [.. Enumerable.Range(0, 200).Select(i => Entry($"Khách {i}", Guid.CreateVersion7(), Guid.Empty))];
        this._care.Page = (request, _) => new(OpStatus.Ok, request.StageId == FakeCustomerCareClient.New ? many : [], null);
        Open(vm, list: false);

        CustomerColumnView column = Columns(view)[0];
        Assert.Equal(200, vm.Customers.Columns[0].Rows.Count);

        // Counted: the containers that exist, at the top and after scrolling to the end.
        Assert.InRange(column.GetVisualDescendants().OfType<ListBoxItem>().Count(), 1, 40);
        ScrollViewer scroll = Find<ListBox>(column, "CardList").GetVisualDescendants().OfType<ScrollViewer>().First();
        scroll.Offset = scroll.Offset.WithY(scroll.Extent.Height);
        Dispatcher.UIThread.RunJobs();
        Assert.InRange(column.GetVisualDescendants().OfType<ListBoxItem>().Count(), 1, 40);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Theory]
    [InlineData(1440)]
    [InlineData(700)]
    public Task TheColumnsOfTheBoard_ShareItsWidth_AndNoneIsTooNarrowOrTooWide(int width)
        => this.RunAsync(width, async (vm, _, view) =>
        {
            this.WithDeals();
            Open(vm, list: false);

            ScrollViewer board = Find<ScrollViewer>(view, "CustomerBoard");
            // The closing columns share the board with the steps.
            double[] widths =
            [
                .. Columns(view).Select(static c => c.Bounds.Width),
                .. board.GetVisualDescendants().OfType<CustomerClosedColumnView>().Select(static c => c.Bounds.Width),
            ];
            Assert.Equal(4, widths.Length);
            double shared = (board.Viewport.Width - 12 - ((widths.Length - 1) * 6)) / widths.Length;
            Assert.All(widths, w => Assert.InRange(w, Math.Clamp(shared, 264, 440) - 1, Math.Clamp(shared, 264, 440)));
            Assert.Equal(shared < 264, board.Extent.Width > board.Viewport.Width);
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task TheTab_IsThereOnlyWithTheRightToRead_AndTheOthersShareTheBar(bool mayRead)
        => this.RunAsync(360, async (vm, window, view) =>
        {
            // The bar is given its workspace as the shell gives it: to the border inside.
            MobileTabBarView bar = new();
            window.Content = bar;
            Dispatcher.UIThread.RunJobs();
            Border border = Find<Border>(bar, "MobileBottomTabBar");
            border.DataContext = vm;
            border.IsVisible = true;
            Dispatcher.UIThread.RunJobs();

            Control tab = Find<Control>(bar, "MobileTabCustomers");
            Button[] shown = [.. bar.GetVisualDescendants().OfType<Button>().Where(static b => b.IsEffectivelyVisible)];
            Assert.Equal(mayRead, tab.IsVisible);
            RailSectionSwitcherView rail = new();
            window.Content = rail;
            Dispatcher.UIThread.RunJobs();
            StackPanel sections = (StackPanel)rail.Content!;
            sections.DataContext = vm;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(mayRead, Find<Grid>(rail, "RailCustomers").IsVisible);
            window.Content = bar;
            Dispatcher.UIThread.RunJobs();
            Assert.All(shown, b => Assert.InRange(b.Bounds.Width, (360.0 / shown.Length) - 12, 360.0 / shown.Length));
            await Task.CompletedTask.ConfigureAwait(true);
        }, mayRead);

    [Theory]
    [InlineData("list")]
    [InlineData("step")]
    [InlineData("record")]
    [InlineData("filter")]
    [InlineData("notice")]
    public Task OnAPhone_EveryButtonOfEachPage_IsTallEnoughToTouch(string page)
        => this.RunAsync(390, async (vm, window, view) =>
        {
            this.WithDeals();
            vm.Navigation.IsCompactLayout = true;
            Open(vm, list: page != "step");
            if (page == "record")
            {
                vm.Customers.OpenCommand.Execute(vm.Customers.Rows[0]);
            }
            else if (page == "filter")
            {
                Press(window, Find<Button>(view, "CustomerFilterButton"));
            }
            else if (page == "notice")
            {
                this._care.Refusal = OpStatus.Forbidden;
                await vm.Customers.FinishCommand.ExecuteAsync(vm.Customers.Rows[0]).ConfigureAwait(true);
            }

            Dispatcher.UIThread.RunJobs();

            // A popup is a tree of its own.
            Control root = page == "filter" ? PhoneSheet.Show(vm) : view;
            Button[] buttons = [.. root.GetVisualDescendants().OfType<Button>()
                .Where(static b => b.IsEffectivelyVisible && b.TemplatedParent is null)];
            Assert.NotEmpty(buttons);
            Assert.All(buttons, static b => Assert.True(b.Bounds.Height >= 44, $"{b.Name} {AutomationProperties.GetName(b)}: {b.Bounds.Height}"));
        });

    [Fact]
    public async Task TheShowcase_SetsTheTaskOfACustomerNamedAlone_AndNamesThem()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 29, 3, 0, 0, TimeSpan.Zero));
        ShowcaseWorkspaceSession session = new(time);
        await using (session.ConfigureAwait(true))
        {
            ICustomerCareClient care = session.CustomerCareClient!;
            CustomerListPage page = await care.LoadCustomersAsync(new CustomerListRequest(time.GetUtcNow(), Nx.Contracts.Omnichannel.Customers.CustomerListFilter.All, Guid.Empty, false), null).ConfigureAwait(true);
            CustomerListEntry byHand = page.Customers.First(static e => e.ConversationId == Guid.Empty);

            CustomerTaskWrite set = await care.SetContactTaskAsync(
                byHand.Key.ContactId, new CustomerTaskDraft(FollowUpKind.Meet, string.Empty, time.GetUtcNow().AddDays(1), Guid.Empty)).ConfigureAwait(true);

            Assert.Equal((OpStatus.Ok, byHand.Key.ContactId, Guid.Empty), (set.Status, set.Open!.ContactId, set.Open.ConversationId));
            Assert.Equal((OpStatus.Ok, byHand.Name), await care.LoadCustomerNameAsync(byHand.Key.ContactId).ConfigureAwait(true));
            Assert.Equal(OpStatus.NotFound, (await care.LoadCustomerNameAsync(Guid.CreateVersion7()).ConfigureAwait(true)).Status);
        }
    }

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
                Open(vm, list: true);
                CustomerSectionView view = new() { DataContext = vm };
                Window window = new() { Width = width, Height = 640, Content = view };
                _ = window.Themed();
                Uri styles = new("avares://Nx.UI.Components/Themes/ControlStyles.axaml");
                window.Styles.Add(new StyleInclude(styles) { Source = styles });
                window.SetRenderScaling(2);
                window.Show();
                Dispatcher.UIThread.RunJobs();
                try
                {
                    Assert.Equal(["Tất cả 9", "Quá hẹn 3", "Hôm nay 1", "Chưa hẹn 3"], vm.Customers.Chips.Select(static c => $"{c.Label} {c.CountText}"));
                    Assert.Equal(9, vm.Customers.Rows.Count);
                    ViewPictures.Save(window, $"{device}-full");

                    Press(window, Find<ItemsControl>(view, "CustomerChips").GetVisualDescendants().OfType<Button>().ElementAt(1));
                    Assert.Equal(3, vm.Customers.Rows.Count);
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

    private static ListBox Cards(Control view)
        => Find<ListBox>(Find<CustomerColumnView>(view, "CustomerListColumn"), "CardList");

    private static ListBoxItem[] Items(Control view)
        => [.. Cards(view).GetVisualDescendants().OfType<ListBoxItem>().OrderBy(static i => i.Bounds.Y)];

    private static void Open(WorkspaceViewModel vm, bool list)
    {
        if (list)
        {
            vm.Customers.ShowListCommand.Execute(null);
        }
        else
        {
            vm.Customers.ShowBoardCommand.Execute(null);
        }

        vm.SwitchSectionCommand.Execute(WorkspaceSection.Crm);
        Dispatcher.UIThread.RunJobs();
    }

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

    // Lan, Hoa and Minh each with an open deal on the first step.
    private void WithDeals()
    {
        foreach (CustomerListEntry entry in this._care.Customers)
        {
            this._care.Deals.Add(entry.Deal!);
        }

        this._care.Page = (request, _) => new(
            OpStatus.Ok, [.. this._care.Customers.Where(e => request.StageId == Guid.Empty || e.Deal!.StageId == request.StageId)], null);
        this._care.Totals = new(OpStatus.Ok, 3, 1, 1, 1, [new(FakeCustomerCareClient.New, 2, 7_000_000)]);
    }

    private static CustomerColumnView[] Columns(Control view)
        => [.. Find<ScrollViewer>(view, "CustomerBoard").GetVisualDescendants().OfType<CustomerColumnView>()];

    private static string[] Names(CustomerColumnView column)
        => [.. column.GetVisualDescendants().OfType<ListBoxItem>().Where(static i => i.IsEffectivelyVisible).OrderBy(static i => i.Bounds.Y)
            .Select(static i => ((CustomerRowViewModel)i.DataContext!).Name)];

    private static Border Card(CustomerColumnView column, string name)
        => column.GetVisualDescendants().OfType<Border>()
            .First(b => b.Classes.Contains("card") && b.DataContext is CustomerRowViewModel row && row.Name == name);

    private static Avalonia.Point Centre(Control target, Window window)
        => target.TranslatePoint(new Avalonia.Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;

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

    // Shows the list with the three customers: one for today, one overdue, one without a task.
    private Task ShowAsync(double width, Func<WorkspaceViewModel, Window, Control, Task> test)
        => this.RunAsync(width, async (vm, window, view) =>
        {
            Open(vm, list: true);
            await test(vm, window, view).ConfigureAwait(true);
        });

    private Task RunAsync(double width, Func<WorkspaceViewModel, Window, Control, Task> test, bool mayRead = true)
        => SharedHeadlessSession.Instance.Dispatch(async () =>
        {
            this._care.Names[s_colleague] = "Trần Bảo";
            this._care.Customers.Add(Entry("Lan", ChannelVmFixture.Contact, ChannelVmFixture.Room, 45_000_000, s_now.AddHours(3), s_colleague));
            this._care.Customers.Add(Entry("Hoa", Guid.Parse("01930000-0000-7000-8000-00000000e303"), Guid.Empty, due: s_now.AddDays(-2)));
            this._care.Customers.Add(Entry("Minh", s_minh, s_minhRoom));
            this._care.Tasks.Add(this._care.Customers[0].Task!);

            string[] rights = mayRead ? [OmnichannelPermissions.Read, OmnichannelPermissions.Handle] : [];
            IWorkspaceSession session = ChannelVmFixture.CreateSession(
                OmnichannelPermissionSet.Create(this._ownsPipelines ? [.. rights, OmnichannelPermissions.OwnPipeline] : rights), withConnection: true);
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
                    CustomerHandle = this._phone,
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
            this._session = session;
            _ = session.CustomerCareClient.Returns(this._care);
            if (this._book is { } book)
            {
                _ = session.CustomerBook.Returns(book);
            }

            _ = session.LoadOmnichannelContactAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult((Nx.Contracts.Common.OpStatus.Ok, this._phone)));
            _ = session.ListPhoneDuplicatesAsync(ChannelVmFixture.Contact, Arg.Any<CancellationToken>())
                .Returns(_ => Task.FromResult<IReadOnlyList<PhoneDuplicateItem>>(this._sameNumber));
            _ = session.ListPhoneDuplicatesAsync(Arg.Is<Guid>(static id => id != ChannelVmFixture.Contact), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IReadOnlyList<PhoneDuplicateItem>>([]));
            WorkspaceViewModel vm = new(session, new UIDispatcher(), this._loc, new InMemoryFilePickerService(), this._time);
            await using (vm.ConfigureAwait(true))
            {
                await vm.InitializeAsync().ConfigureAwait(true);
                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                CustomerSectionView view = new() { DataContext = vm };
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

    // Several pipelines: the chooser, the closing columns and their dialog, the member's own page and the menus.
    private static readonly Guid s_warranty = Guid.Parse("01930000-0000-7000-8000-00000000d102");
    private static readonly Guid s_received = Guid.Parse("01930000-0000-7000-8000-00000000d201");
    private const string LongName = "Bảo hành và chăm sóc sau bán hàng dài 40";

    // Set by a test whose member may make pipelines of their own.
    private bool _ownsPipelines;

    private static CustomerPipeline Warranty(string name = "Bảo hành", Guid owner = default)
        => new(
            s_warranty, name, 1, false, owner, false, true,
            [
                new(s_received, "Tiếp nhận", 0xFF3B82F6, 0, false),
                new(Guid.Parse("01930000-0000-7000-8000-00000000d202"), "Đang sửa", 0xFF22C55E, 1, false),
            ]);

    private static CustomerClosedColumnView Won(Control view)
        => view.GetVisualDescendants().OfType<CustomerClosedColumnView>()
            .First(static c => c.IsEffectivelyVisible && c.DataContext is CustomerClosedColumnViewModel { Outcome: DealOutcome.Won });

    private void WithClosedDeal()
    {
        CustomerListEntry entry = this._care.Customers[2];
        this._care.Won.Add(entry with
        {
            Name = "Hà",
            Deal = entry.Deal! with
            {
                DealId = Guid.CreateVersion7(),
                Outcome = DealOutcome.Won,
                ClosedAtUtc = s_now.AddDays(-1),
            },
        });
    }

    // A pipeline somebody made while the app was open.
    private void Ship(CustomerPipeline pipeline)
    {
        this._care.Others.Add(pipeline);
        this._care.PushPipelines();
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task UntilShown(Func<bool> done)
    {
        for (int i = 0; i < 300 && !done(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10).ConfigureAwait(true);
        }

        Assert.True(done());
    }

    private static void ContextKey(Window window, Control card)
    {
        _ = card.GetVisualAncestors().OfType<ListBoxItem>().First().Focus();
        window.KeyPressQwerty(PhysicalKey.ContextMenu, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.ContextMenu, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    [Theory]
    [InlineData(AppLocale.Vietnamese)]
    [InlineData(AppLocale.English)]
    public Task TheChooser_FitsAPhoneWithALongName_AndItsMenuChangesThePipeline(AppLocale locale)
        => this.RunAsync(320, async (vm, window, view) =>
        {
            this._loc.Locale = locale;
            this.Ship(Warranty(LongName));
            this.WithDeals();
            vm.Navigation.IsCompactLayout = true;
            Open(vm, list: false);

            Button chooser = Find<Button>(view, "CustomerPipelineButton");
            Assert.True(chooser.IsEffectivelyVisible);
            Assert.True(chooser.Bounds.Height >= 44);
            Assert.True(chooser.Bounds.Right <= 320);
            Press(window, chooser);

            MenuItem[] entries = [.. ((CustomerSectionView)view).PipelineMenu!.Items.OfType<MenuItem>()];
            MenuItem warranty = entries.Single(e => AutomationProperties.GetName(e)?.StartsWith(LongName, StringComparison.Ordinal) == true);
            warranty.Command!.Execute(warranty.CommandParameter);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(LongName, Find<TextBlock>(view, "CustomerPipelineTitle").Text);
            Assert.True(chooser.Bounds.Right <= 320);
            Assert.Contains(LongName, AutomationProperties.GetName(chooser), StringComparison.Ordinal);
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Fact]
    public Task CtrlRight_FromTheLastStep_Asks_AndEscapeSendsNothing() => this.RunAsync(1440, async (vm, window, view) =>
    {
        this.WithDeals();
        Open(vm, list: false);
        CustomerColumnView[] columns = Columns(view);
        _ = Card(columns[0], "Minh").GetVisualAncestors().OfType<ListBoxItem>().First().Focus();
        window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        await UntilShown(() => Names(columns[1]).Length == 1).ConfigureAwait(true);
        _ = Card(columns[1], "Minh").GetVisualAncestors().OfType<ListBoxItem>().First().Focus();

        window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();

        Assert.True(vm.Customers.Closing.IsOpen);
        CustomerCloseDealView dialog = view.GetVisualDescendants().OfType<CustomerCloseDealView>().Single();
        Assert.True(dialog.IsEffectivelyVisible);
        Assert.True(Find<TextBox>(dialog, "CloseAmountBox").IsFocused);
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.False(vm.Customers.Closing.IsOpen);
        Assert.DoesNotContain(this._care.Calls, static c => c.StartsWith("win", StringComparison.Ordinal));
    });

    [Fact]
    public Task TheMenuOfACard_OffersTheOtherPipelines() => this.RunAsync(1440, async (vm, window, view) =>
    {
        this.Ship(Warranty());
        this.WithDeals();
        Open(vm, list: false);

        CustomerColumnView first = Columns(view)[0];
        ContextKey(window, Card(first, "Minh"));

        MenuItem change = first.RowMenu!.Items.OfType<MenuItem>().Last();
        Assert.Equal(this._loc.Get("CustomerChangePipeline"), change.Header);
        MenuItem target = Assert.Single(change.Items.OfType<MenuItem>());
        target.Command!.Execute(target.CommandParameter);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains($"move 1 {s_received}", this._care.Calls);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task ACardDraggedToTheEdge_ScrollsTheBoard_AndDropsOnAClosingColumn() => this.RunAsync(700, async (vm, window, view) =>
    {
        this.WithDeals();
        Open(vm, list: false);
        ScrollViewer board = Find<ScrollViewer>(view, "CustomerBoard");
        Assert.True(board.Extent.Width > board.Viewport.Width);
        CustomerColumnView first = Columns(view)[0];
        Avalonia.Point from = Centre(Card(first, "Minh"), window);
        Avalonia.Point edge = board.TranslatePoint(new Avalonia.Point(board.Bounds.Width - 10, 200), window)!.Value;

        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(edge, RawInputModifiers.LeftMouseButton);
        await UntilShown(() => board.Offset.X >= board.Extent.Width - board.Viewport.Width - 1).ConfigureAwait(true);
        CustomerClosedColumnView lost = view.GetVisualDescendants().OfType<CustomerClosedColumnView>()
            .First(static c => c.DataContext is CustomerClosedColumnViewModel { Outcome: DealOutcome.Lost });
        Avalonia.Point over = Centre(lost, window);
        window.MouseMove(over, RawInputModifiers.LeftMouseButton);
        window.MouseUp(over, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        Assert.True(vm.Customers.Closing.IsOpen);
        Assert.True(vm.Customers.Closing.IsLosing);
    });

    [Fact]
    public Task AClosedCard_OffersToOpenAgain() => this.RunAsync(1440, async (vm, window, view) =>
    {
        this.WithDeals();
        this.WithClosedDeal();
        this._care.Deals.Add(this._care.Won[0].Deal!);
        Open(vm, list: false);
        await UntilShown(() => Won(view).DataContext is CustomerClosedColumnViewModel { Cards.Count: 1 }).ConfigureAwait(true);
        CustomerClosedColumnView won = Won(view);
        Border card = won.GetVisualDescendants().OfType<Border>().First(static b => b.Classes.Contains("card"));
        Assert.StartsWith("Hà, ", AutomationProperties.GetName(card), StringComparison.Ordinal);

        ContextKey(window, card);

        MenuItem reopen = won.CardMenu!.Items.OfType<MenuItem>().First();
        Assert.Equal(this._loc.Get("CustomerReopen"), reopen.Header);
        reopen.Command!.Execute(reopen.CommandParameter);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("reopen 1", this._care.Calls);
    });

    [Fact]
    public Task TheMembersOwnPipelines_AreAPage_LeftStepByStepWithEscape()
    {
        this._ownsPipelines = true;
        return this.RunAsync(360, async (vm, window, view) =>
        {
            this.Ship(Warranty(owner: ChannelSessionFixture.Me));
            vm.Navigation.IsCompactLayout = true;
            Open(vm, list: false);
            vm.Customers.Pipelines.OpenCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            CustomerPipelinesView page = view.GetVisualDescendants().OfType<CustomerPipelinesView>().Single();
            Assert.True(page.IsEffectivelyVisible);
            Assert.Equal(this._loc.Get("PipelineBack"), AutomationProperties.GetName(Find<Button>(page, "PipelinesBackButton")));
            Assert.True(Find<Button>(page, "PipelinesBackButton").Bounds.Height >= 44);
            Button edit = page.GetVisualDescendants().OfType<Button>().First(static b => b.Classes.Contains("edit"));
            Press(window, edit);
            Assert.True(vm.Customers.Pipelines.IsEditing);

            // A step's handle dragged below the next step changes their order.
            ItemsControl steps = Find<ItemsControl>(page, "PipelineStepLines");
            Border handle = steps.GetVisualDescendants().OfType<Border>().First(static b => b.Classes.Contains("handle"));
            Control second = steps.ContainerFromIndex(1)!;
            window.MouseDown(Centre(handle, window), MouseButton.Left);
            Avalonia.Point below = second.TranslatePoint(new Avalonia.Point(20, second.Bounds.Height - 4), window)!.Value;
            window.MouseMove(below, RawInputModifiers.LeftMouseButton);
            window.MouseUp(below, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Contains($"order stages 01930000-0000-7000-8000-00000000d202 {s_received}", this._care.Shapes);

            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.Customers.Pipelines.IsOpen);
            Assert.False(vm.Customers.Pipelines.IsEditing);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.False(vm.Customers.Pipelines.IsOpen);
            await Task.CompletedTask.ConfigureAwait(true);
        });
    }

    [Fact]
    public Task TheCareCardAndLine_NameThePipeline_AndMoveTheDeal() => this.RunAsync(1100, async (vm, window, view) =>
    {
        this.Ship(Warranty());
        this.WithDeals();
        Open(vm, list: true);
        // Minh: the card of Lan was read for the open conversation before the deals were there.
        Tap(window, Items(view)[2]);
        await UntilShown(() => vm.CustomerCare.CanChangePipeline).ConfigureAwait(true);

        CustomerCareCardView card = view.GetVisualDescendants().OfType<CustomerCareCardView>().Single();
        Assert.Equal("Bán hàng", Find<TextBlock>(card, "CarePipelineName").Text);
        Press(window, Find<Button>(card, "CarePipelineButton"));
        MenuItem target = Assert.Single(card.PipelineMenu!.Items.OfType<MenuItem>());
        card.PipelineMenu.Close();

        CustomerCareLineView line = new() { DataContext = vm };
        window.Content = line;
        Dispatcher.UIThread.RunJobs();
        Button more = Find<Button>(line, "CareLinePipelineButton");
        Assert.True(more.IsEffectivelyVisible);
        Assert.Equal(this._loc.Get("CustomerChangePipeline"), AutomationProperties.GetName(more));
        Press(window, more);
        MenuItem same = Assert.Single(line.PipelineMenu!.Items.OfType<MenuItem>());
        same.Command!.Execute(same.CommandParameter);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(target.Command!.GetType(), same.Command.GetType());
        Assert.Contains($"move 1 {s_received}", this._care.Calls);
    });

    [Theory]
    [InlineData(360, true)]
    [InlineData(1320, false)]
    public Task ThePlaceholderRows_AreAsHighAsTheRealOnes(int width, bool touch)
    {
        this._book = new();
        this._book.Customers.AddRange(Enumerable.Range(0, 2).Select(static i => new CustomerBookRow
        {
            ContactId = Guid.CreateVersion7(),
            Name = i == 0 ? "Lan" : "Hoa",
            MaskedPhone = "•••567",
            Channels = [ChannelKind.ZaloPersonal],
            StageId = FakeCustomerCareClient.New,
            LastMessageAtUtc = s_now.AddDays(-1),
        }));
        return this.RunAsync(width, async (vm, window, view) =>
        {
            if (touch)
            {
                this.WithPhoneStyles(window);
                vm.Navigation.IsCompactLayout = true;
            }

            this.WithDeals();
            Open(vm, list: true);
            List<string> wrong = [];
            Compare(wrong, "list", SkeletonKind.CustomerRows, touch, Items(view));

            Open(vm, list: false);
            if (touch)
            {
                Dispatcher.UIThread.RunJobs();
            }

            Compare(wrong, "board", SkeletonKind.BoardCards, touch, [.. view.GetVisualDescendants().OfType<CustomerColumnView>().First(static c => c.IsEffectivelyVisible && c.GetVisualDescendants().OfType<ListBoxItem>().Count() > 1).GetVisualDescendants().OfType<ListBoxItem>()]);

            vm.Customers.ShowBookCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            CustomerBookView book = view.GetVisualDescendants().OfType<CustomerBookView>().Single();
            Compare(wrong, "book", SkeletonKind.BookRows, touch, [.. book.GetVisualDescendants().OfType<ListBoxItem>().Where(static i => i.IsEffectivelyVisible)]);

            Assert.True(wrong.Count == 0, string.Join("; ", wrong));
            await Task.CompletedTask.ConfigureAwait(true);
        });
    }

    [Theory]
    [InlineData(360, true, true, true)]
    [InlineData(360, true, true, false)]
    [InlineData(360, true, false, false)]
    [InlineData(360, true, false, true)]
    [InlineData(1320, false, true, true)]
    [InlineData(1320, false, true, false)]
    [InlineData(1320, false, false, false)]
    [InlineData(1320, false, false, true)]
    public Task ThePlaceholderOfTheCareCard_IsAsHighAsTheCard(int width, bool touch, bool deal, bool task)
        => this.ShowAsync(width, async (vm, window, view) =>
        {
            if (touch)
            {
                this.WithPhoneStyles(window);
                vm.Navigation.IsCompactLayout = true;
            }

            if (deal)
            {
                this.WithDeals();
            }

            this._care.Tasks.Clear();
            if (task)
            {
                this._care.Tasks.Add(this._care.Customers[1].Task ?? this._care.Customers[0].Task! with { ContactId = this._care.Customers[1].Deal!.ContactId });
            }

            this.OpenRecordOfHoa(window, view);
            CustomerRecordView record = view.GetVisualDescendants().OfType<CustomerRecordView>().Single();
            await UntilShown(() => !vm.CustomerCare.IsHoldingLayout).ConfigureAwait(true);
            Dispatcher.UIThread.RunJobs();
            Control content = Find<StackPanel>(record.GetVisualDescendants().OfType<CustomerCareCardView>().Single(), "CareContent");
            SkeletonRows blocks = new() { Kind = SkeletonKind.CareCard, IsTouch = touch, HasDeal = deal };

            string parts = string.Join(", ", ((StackPanel)content).Children.Where(static c => c.IsVisible && c.Bounds.Height > 0)
                .Select(static c => $"{c.Name ?? c.GetType().Name} {c.Bounds.Height}"));
            Assert.True(Math.Abs(content.Bounds.Height - blocks.Pitch) <= 1, $"card {content.Bounds.Height}, blocks {blocks.Pitch}: {parts}");
        });

    [Theory]
    [InlineData(360, true)]
    [InlineData(1320, false)]
    public Task OldRows_AreDimmed_AndOutOfReachOfPointerKeyboardAndScreenReader(int width, bool touch)
        => this.ShowAsync(width, async (vm, window, view) =>
        {
            if (touch)
            {
                this.WithPhoneStyles(window);
                vm.Navigation.IsCompactLayout = true;
                Dispatcher.UIThread.RunJobs();
            }

            ListBoxItem item = Items(view)[0];
            AgedRows rows = item.GetVisualAncestors().OfType<AgedRows>().First();
            AutomationPeer peer = ControlAutomationPeer.CreatePeerForElement(rows);
            Assert.NotEmpty(peer.GetChildren());
            TextBlock spoken = Find<TextBlock>(view, "CustomerLoading");
            TaskCompletionSource hold = new();
            this._care.HoldList = hold;

            vm.Customers.ChooseChipCommand.Execute(vm.Customers.Chips[3]);
            Dispatcher.UIThread.RunJobs();

            Assert.True(item.IsEffectivelyVisible);
            Assert.False(item.IsEffectivelyEnabled);
            Assert.False(item.Focus());
            Assert.True(rows.Opacity < 1);
            Assert.Empty(peer.GetChildren());
            ViewPictures.Save(window, $"crm-old-rows-{width}");
            Tap(window, item);
            Assert.False(vm.Customers.Record.IsOpen);
            // Nothing is said while no placeholder is shown.
            Assert.False(spoken.IsEffectivelyVisible);

            this._time.Advance(LoadingPlaceholder.ShowDelay);
            Dispatcher.UIThread.RunJobs();

            Assert.True(spoken.IsEffectivelyVisible);
            Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(spoken));
            Assert.DoesNotContain(Items(view), static i => i.IsEffectivelyVisible);
            ViewPictures.Save(window, $"crm-list-loading-{width}");

            hold.SetResult();
            await Task.Yield();
            this._time.Advance(LoadingPlaceholder.MinimumShown);
            Dispatcher.UIThread.RunJobs();

            Assert.False(spoken.IsEffectivelyVisible);
            Assert.True(rows.IsEnabled);
            Assert.Equal(1, rows.Opacity);
        });

    [Theory]
    [InlineData(360, true, 100)]
    [InlineData(1320, false, 100)]
    [InlineData(360, true, 400)]
    [InlineData(1320, false, 400)]
    public Task TheRecord_ShowsWhoItIsAtOnce_AndNothingMovesWhenTheCareArrives(int width, bool touch, int answeredAfter)
        => this.ShowAsync(width, async (vm, window, view) =>
        {
            if (touch)
            {
                this.WithPhoneStyles(window);
                vm.Navigation.IsCompactLayout = true;
            }

            this.WithDeals();
            this._care.Tasks.Add(this._care.Customers[0].Task! with { ContactId = s_minh });
            Dispatcher.UIThread.RunJobs();
            TaskCompletionSource hold = new();
            this._care.HoldLoad = hold;
            // Minh has a conversation, so the parts above and below the care card are there too; the card has not been
            // read for Minh before.
            Tap(window, Items(view).Single(static i => ((CustomerRowViewModel)i.DataContext!).Name == "Minh"));
            CustomerRecordView record = view.GetVisualDescendants().OfType<CustomerRecordView>().Single();
            Control panels = Find<Control>(record, "CustomerRecordPanels");
            await UntilShown(() => vm.Customers.Record.IsReady && panels.IsEffectivelyVisible).ConfigureAwait(true);

            Assert.True(vm.CustomerCare.IsHoldingLayout);
            Assert.True(vm.Customers.Record.IsReady);
            Assert.True(panels.IsEffectivelyVisible);
            Assert.Equal(0, panels.Opacity);
            Assert.Equal("Minh", Find<TextBlock>(record, "CustomerRecordName").Text);
            Assert.True(Find<Control>(record, "CustomerRecordPicture").IsEffectivelyVisible);
            Assert.False(string.IsNullOrEmpty(Find<TextBlock>(record, "CustomerRecordRowStep").Text));

            string[] parts =
            [
                "CustomerRecordHeader", "CustomerRecordPicture", "CustomerRecordName", "CustomerRecordIdentity",
                "CustomerRecordCare", "CustomerRecordPanels",
            ];
            double[] Measure()
            {
                Dispatcher.UIThread.RunJobs();
                return
                [
                    .. parts.Select(n => Top(Find<Control>(record, n), window)),
                    Find<Control>(record, "CustomerRecordCare").Bounds.Height,
                ];
            }

            double[] first = Measure();
            this._time.Advance(TimeSpan.FromMilliseconds(100));
            Assert.Equal(first, Measure());
            if (answeredAfter > 200)
            {
                this._time.Advance(TimeSpan.FromMilliseconds(110));
                Assert.Equal(first, Measure());
                Assert.Equal(1, Find<Control>(record, "CareSkeleton").Opacity);
                ViewPictures.Save(window, $"crm-record-loading-{width}");
                this._time.Advance(TimeSpan.FromMilliseconds(answeredAfter - 210));
                Assert.Equal(first, Measure());
            }
            else
            {
                Assert.Equal(0, Find<Control>(record, "CareSkeleton").Opacity);
            }

            hold.SetResult();
            await Task.Yield();
            this._time.Advance(LoadingPlaceholder.MinimumShown);
            double[] after = Measure();

            Assert.False(vm.CustomerCare.IsHoldingLayout);
            Assert.Equal(1, panels.Opacity);
            Assert.Equal(first, after);
        });

    [Theory]
    [InlineData(360, true)]
    [InlineData(1320, false)]
    public Task ASlowColumn_AndASlowBook_ShowTheirPlaceholders(int width, bool touch)
    {
        this._book = new();
        return this.RunAsync(width, async (vm, window, view) =>
        {
            if (touch)
            {
                this.WithPhoneStyles(window);
                vm.Navigation.IsCompactLayout = true;
            }

            this.WithDeals();
            TaskCompletionSource column = new();
            this._care.HoldList = column;
            Open(vm, list: false);
            this._time.Advance(LoadingPlaceholder.ShowDelay);
            Dispatcher.UIThread.RunJobs();

            Assert.Contains(view.GetVisualDescendants().OfType<SkeletonRows>(), static s => s.Name == "CardSkeleton" && s.IsEffectivelyVisible);
            ViewPictures.Save(window, $"crm-board-loading-{width}");
            column.SetResult();
            await Task.Yield();

            TaskCompletionSource page = new();
            this._book!.HoldPage = page;
            vm.Customers.ShowBookCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            this._time.Advance(LoadingPlaceholder.ShowDelay);
            Dispatcher.UIThread.RunJobs();

            Assert.Contains(view.GetVisualDescendants().OfType<SkeletonRows>(), static s => s.Name == "BookSkeleton" && s.IsEffectivelyVisible);
            ViewPictures.Save(window, $"crm-book-loading-{width}");
            page.SetResult();
            await Task.Yield();
        });
    }

    private static void Compare(List<string> wrong, string where, SkeletonKind kind, bool touch, ListBoxItem[] rows)
    {
        SkeletonRows blocks = new() { Kind = kind, IsTouch = touch };
        double[] tops = [.. rows.Where(static r => r.IsEffectivelyVisible).Select(static r => r.Bounds.Y).OrderBy(static y => y)];
        double real = tops.Length > 1 ? tops[1] - tops[0] : -1;
        if (Math.Abs(real - blocks.Pitch) > 1)
        {
            wrong.Add($"{where}: row {real} (heights {string.Join('/', rows.Select(static r => r.Bounds.Height))}), blocks {blocks.Pitch}");
        }
    }
}
