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
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Shell.Platform;
using Nx.UI.Components.Views.Customers;
using Nx.UI.Components.Views.Customers.Book;
using Nx.UI.Components.Views.Customers.Pipelines;
using Nx.UI.Components.Views.Customers.Record;
using Nx.UI.Components.Views.Filters;
using Nx.UI.Components.Views.Rooms;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations.NewChat;
using Nx.UI.ViewModels.Workspace.Customers;
using Xunit;

namespace Nx.UI.Tests.Omnichannel.Customers;

/// <summary>All customers as a member uses it, on a computer and on a phone.</summary>
[Collection("Headless")]
public sealed class CustomerBookHeadlessTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_minh = Guid.Parse("01930000-0000-7000-8000-00000000e302");

    private readonly FakeTimeProvider _time = new(s_now);
    private readonly FakeCustomerCareClient _care = new();
    private readonly FakeCustomerBook _book = new();
    private readonly LocalizationService _loc = new();

    [Fact]
    public Task TheThirdView_IsChosenOnItsSwitch_AndTakesThePlaceOfTheOthers() => this.RunAsync(1280, async (vm, window, view) =>
    {
        Button third = Find<Button>(view, "BookViewButton");
        Assert.Equal("Tất cả khách", third.Content);

        Press(window, third);

        Assert.True(vm.Customers.IsBook);
        Assert.Equal("Tất cả khách, Đã chọn", AutomationProperties.GetName(third));
        Assert.True(Find<CustomerBookView>(view, null).IsEffectivelyVisible);
        Assert.False(Find<Button>(view, "CustomerFilterButton").IsEffectivelyVisible);
        Assert.False(Find<CustomerColumnView>(view, "CustomerListColumn").IsEffectivelyVisible);

        Press(window, Find<Button>(view, "ListViewButton"));

        Assert.False(Find<CustomerBookView>(view, null).IsEffectivelyVisible);
        Assert.True(Find<CustomerColumnView>(view, "CustomerListColumn").IsEffectivelyVisible);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Theory]
    [InlineData(1280, true, true, true, true)]
    [InlineData(900, false, true, true, true)]
    [InlineData(800, false, false, true, true)]
    [InlineData(680, false, false, false, true)]
    [InlineData(600, false, false, false, false)]
    public Task ANarrowTable_DropsItsColumnsInOrder(int width, bool purchase, bool tags, bool bought, bool person)
        => this.ShowAsync(width, async (_, _, view) =>
        {
            Control row = Rows(view)[0];
            Assert.Equal(purchase, Find<Button>(view, "BookHeadLastPurchase").IsEffectivelyVisible);
            Assert.Equal(bought, Find<Button>(view, "BookHeadBought").IsEffectivelyVisible);
            Assert.Equal(
                (purchase, tags, bought, person),
                (Cell(row, "purchase"), Cell(row, "tags"), Cell(row, "bought"), Cell(row, "person")));
            // What never goes.
            Assert.True(Cell(row, "phone") && Cell(row, "message"));
            Assert.True(Find<Button>(view, "BookHeadName").IsEffectivelyVisible);
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Fact]
    public Task ARow_ShowsItsColumns_AndSaysNoNumber() => this.ShowAsync(1280, async (_, _, view) =>
    {
        Control row = Rows(view)[0];
        string[] texts = [.. row.GetVisualDescendants().OfType<TextBlock>().Where(static t => t.IsEffectivelyVisible).Select(static t => t.Text ?? string.Empty)];
        Assert.Contains("Lan", texts);
        Assert.Contains("•••567", texts);
        Assert.Contains("Báo giá", texts);
        Assert.Contains("Tôi", texts);
        Assert.Contains("2 lần", texts);
        string name = AutomationProperties.GetName(row)!;
        Assert.Contains("Lan", name, StringComparison.Ordinal);
        Assert.DoesNotContain("567", name, StringComparison.Ordinal);

        // Nothing in the tree a screen reader walks holds the digits.
        Assert.All(
            row.GetVisualDescendants().OfType<TextBlock>().Where(static t => t.Text?.Contains("567", StringComparison.Ordinal) == true),
            static t => Assert.Equal(AccessibilityView.Raw, AutomationProperties.GetAccessibilityView(t)));
        Button add = Find<Button>(view, "BookAddButton");
        Assert.Equal("Thêm khách", AutomationProperties.GetName(add));
        Assert.Equal("Lọc", AutomationProperties.GetName(Find<Button>(view, "BookFilterButton")));
        Assert.Equal("Tìm khách", AutomationProperties.GetName(Find<TextBox>(view, "BookSearchBox")));
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Theory]
    [InlineData("tap")]
    [InlineData("click")]
    [InlineData("enter")]
    public Task ARow_OpensTheRecordBesideTheTable(string how) => this.ShowAsync(1280, async (vm, window, view) =>
    {
        ListBoxItem lan = Items(view)[0];
        if (how == "tap")
        {
            lan.RaiseEvent(new TappedEventArgs(InputElement.TappedEvent, null!) { Source = Rows(view)[0] });
        }
        else if (how == "click")
        {
            Click(window, lan);
        }
        else
        {
            _ = lan.Focus();
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        }

        Dispatcher.UIThread.RunJobs();

        Assert.True(vm.Customers.Record.IsOpen);
        Assert.Equal(ChannelVmFixture.Contact, vm.Customers.Record.ContactId);
        Assert.True(Find<CustomerBookView>(view, null).IsEffectivelyVisible);
        CustomerRecordView record = view.GetVisualDescendants().OfType<CustomerRecordView>().Single();
        Assert.True(record.IsEffectivelyVisible);
        Assert.Equal("05/03/1990", Find<TextBlock>(record, "CustomerRecordBirthday").Text);
        Assert.Equal("lan@example.com", Find<TextBlock>(record, "CustomerRecordEmail").Text);
        Assert.Equal("Nữ", Find<TextBlock>(record, "CustomerRecordGender").Text);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task ARecordWithoutAConversation_HasNameNumberDetailsAndCare_ButNothingToWriteTo() => this.ShowAsync(1280, async (vm, window, view) =>
    {
        Click(window, Items(view)[1]);

        CustomerRecordView record = view.GetVisualDescendants().OfType<CustomerRecordView>().Single();
        Assert.Equal("Lan Nguyễn", Find<TextBlock>(record, "CustomerRecordName").Text);
        Assert.Equal("0900000123", Find<TextBlock>(record, "CustomerRecordPhone").Text);
        Assert.False(Find<Button>(record, "CustomerMessageButton").IsEffectivelyVisible);
        Assert.False(Find<StackPanel>(record, "CustomerRecordPanels").IsEffectivelyVisible);
        Assert.True(Find<Button>(record, "CustomerDetailsEdit").IsEffectivelyVisible);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task TheDetails_AreEditedWithOneButton() => this.ShowAsync(1280, async (vm, window, view) =>
    {
        Click(window, Items(view)[0]);
        CustomerRecordView record = view.GetVisualDescendants().OfType<CustomerRecordView>().Single();

        Press(window, Find<Button>(record, "CustomerDetailsEdit"));

        TextBox email = Find<TextBox>(record, "DetailsEmailBox");
        Assert.Equal("lan@example.com", email.Text);
        Assert.Equal("Email", AutomationProperties.GetName(email));
        ComboBox day = Find<ComboBox>(record, "DetailsDayBox");
        Assert.Equal(5, day.SelectedItem);
        Assert.Equal("Ngày", AutomationProperties.GetName(day));
        // The box writes what is chosen; with nothing chosen it shows its placeholder and no dash over it.
        Assert.Equal(["5"], Written(day));
        day.SelectedItem = null;
        Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain("–", Written(day));
        day.SelectedItem = 5;
        email.Text = "moi@example.com";
        RadioButton other = record.GetVisualDescendants().OfType<RadioButton>().Single(static r => (r.Content as string) == "Khác");
        Click(window, other);

        Press(window, Find<Button>(record, "CustomerDetailsSave"));

        Assert.Equal(
            (ChannelVmFixture.Contact, "moi@example.com", Nx.Contracts.Identity.Members.MemberGender.Other),
            (this._book.Saved[0].Contact, this._book.Saved[0].Details.Email, this._book.Saved[0].Details.Gender));
        Assert.Equal("moi@example.com", Find<TextBlock>(record, "CustomerRecordEmail").Text);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task TypingVietnameseInTheSearch_AsksWithTheLettersAsTyped() => this.ShowAsync(1280, async (vm, window, view) =>
    {
        TextBox search = Find<TextBox>(view, "BookSearchBox");
        _ = search.Focus();
        this._book.Requests.Clear();

        window.KeyTextInput("Nguyễn Đức");
        Dispatcher.UIThread.RunJobs();
        this._time.Advance(TimeSpan.FromMilliseconds(300));
        for (int i = 0; i < 500 && this._book.Requests.Count == 0; i++)
        {
            await Task.Delay(10).ConfigureAwait(true);
            Dispatcher.UIThread.RunJobs();
        }

        Assert.Equal("Nguyễn Đức", Assert.Single(this._book.Requests).Request.Text);
        Assert.Equal(CustomerBookViewModel.MaxSearchLength, search.MaxLength);
    });

    [Fact]
    public Task AHead_IsPressedToOrder_AndSaysWhichWay() => this.ShowAsync(1280, async (vm, window, view) =>
    {
        Button head = Find<Button>(view, "BookHeadName");
        Assert.Equal("Khách", AutomationProperties.GetName(head));

        Click(window, head);

        Assert.Equal((CustomerBookOrder.Name, true), (this._book.Requests[^1].Request.Order, this._book.Requests[^1].Request.Ascending));
        Assert.Equal("Khách, tăng dần", AutomationProperties.GetName(head));
        foreach ((string name, CustomerBookOrder order) in new[]
                 {
                     ("BookHeadBought", CustomerBookOrder.TimesBought),
                     ("BookHeadLastPurchase", CustomerBookOrder.LastPurchase),
                     ("BookHeadLastMessage", CustomerBookOrder.LastMessage),
                 })
        {
            Press(window, Find<Button>(view, name));
            Assert.Equal(order, this._book.Requests[^1].Request.Order);
        }

        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task TheFilterPanel_NarrowsTheList_AndTheButtonCounts() => this.ShowAsync(1280, async (vm, window, view) =>
    {
        Button filter = Find<Button>(view, "BookFilterButton");
        Press(window, filter);
        Control panel = (Control)((Flyout)filter.Flyout!).Content!;

        Button chosen = Find<ItemsControl>(panel, "BookPhoneChoices").GetVisualDescendants().OfType<Button>().ElementAt(1);
        Press(window, chosen);

        Assert.Equal(Nx.Contracts.Omnichannel.Conversations.InboxPhoneFilter.WithPhone, this._book.Requests[^1].Request.Phone);
        Button now = Find<ItemsControl>(panel, "BookPhoneChoices").GetVisualDescendants().OfType<Button>().ElementAt(1);
        Assert.Equal("Có số, Đã chọn", AutomationProperties.GetName(now));
        Assert.Equal("1", Find<TextBlock>(view, "BookFilterCount").Text);
        Assert.Equal("Lọc, đang chọn 1", AutomationProperties.GetName(filter));

        Press(window, Find<Button>(panel, "BookClearButton"));

        Assert.False(Find<TextBlock>(view, "BookFilterCount").IsEffectivelyVisible);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task ScrollingBackToTheTop_ReadsAListThatLostARow() => this.ShowAsync(1280, async (vm, window, view) =>
    {
        List<CustomerBookRow> first = [.. Enumerable.Range(0, 40).Select(static i => Row(Guid.CreateVersion7(), $"K{i:00}"))];
        CustomerBookRow gone = Row(Guid.CreateVersion7(), "Đi");
        CustomerBookKey next = new(first[^1].ContactId, 1, "K39");
        bool moved = false;
        this._book.Page = (_, after) => after is null
            ? new(OpStatus.Ok, first, next, 41)
            : new(OpStatus.Ok, moved ? [] : [gone], null);
        vm.CustomerBook.RetryCommand.Execute(null);
        vm.CustomerBook.LoadMoreCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        ScrollViewer scroll = Find<ListBox>(view, "BookRows").GetVisualDescendants().OfType<ScrollViewer>().First();
        scroll.Offset = new Vector(0, 600);
        Dispatcher.UIThread.RunJobs();
        moved = true;
        this._care.PushDeal(new(Guid.CreateVersion7(), gone.ContactId, FakeCustomerCareClient.New, string.Empty, null, DealOutcome.Won, DealLostReason.None, s_now, 2));
        Dispatcher.UIThread.RunJobs();
        this._book.Requests.Clear();

        scroll.Offset = new Vector(0, 300);
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(this._book.Requests);

        scroll.Offset = default;
        Dispatcher.UIThread.RunJobs();

        Assert.Null(this._book.Requests[0].After);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task RefusedValuesAndABackwardsRange_AreWrittenAtTheirFields() => this.ShowAsync(1280, async (vm, window, view) =>
    {
        Press(window, Find<Button>(view, "BookAddButton"));
        Press(window, Find<Button>(view, "CustomerAddMore"));
        vm.CustomerBook.Add.Name = "Mai";
        vm.CustomerBook.Add.Phone = "12";
        vm.CustomerBook.Add.Details.Email = "mai";
        vm.CustomerBook.Add.Details.Day = 3;
        Dispatcher.UIThread.RunJobs();
        Press(window, Find<Button>(view, "CustomerAddSave"));

        string[] errors = ["CustomerAddPhoneError", "DetailsEmailError", "DetailsBirthdayError"];
        foreach (string name in errors)
        {
            TextBlock said = Find<TextBlock>(view, name);
            Assert.True(said.IsEffectivelyVisible, name);
            Assert.NotEmpty(said.Text!);
        }

        vm.CustomerBook.Add.CloseCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Button filter = Find<Button>(view, "BookFilterButton");
        Press(window, filter);
        Control panel = (Control)((Flyout)filter.Flyout!).Content!;
        Press(window, Find<ItemsControl>(panel, "BookDateChoices").GetVisualDescendants().OfType<Button>().Last());
        Find<CalendarDatePicker>(panel, "BookFromDate").SelectedDate = new DateTime(2026, 12, 10);
        Find<CalendarDatePicker>(panel, "BookToDate").SelectedDate = new DateTime(2026, 12, 5);
        Dispatcher.UIThread.RunJobs();

        Assert.True(Find<TextBlock>(panel, "BookRangeNotice").IsEffectivelyVisible);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Theory]
    [InlineData(1280, false)]
    [InlineData(390, true)]
    public Task ACustomerWithoutAConversation_IsOfferedADealAndATask_AndBothSave(int width, bool compact) => this.ShowAsync(width, async (vm, window, view) =>
    {
        Tap(Items(view)[1]);
        Assert.False(vm.Customers.Record.HasConversation);

        Press(window, Find<Button>(view, "CareOpenDealButton"));

        Assert.Contains($"open {s_minh} {Guid.Empty}", this._care.Calls);
        Assert.True(vm.CustomerCare.HasOpenDeal);

        Button add = Find<Button>(view, "CareAddTaskButton");
        Assert.True(add.IsEffectivelyVisible);
        Press(window, add);
        Button time = window.GetVisualDescendants().OfType<ItemsControl>().First(static c => c.Name == "CareTimes")
            .GetVisualDescendants().OfType<Button>().Last();
        Press(window, time);

        Assert.Contains($"set contact {s_minh}", this._care.Calls);
        Assert.False(vm.CustomerCare.TaskForm.IsOpen);
        Assert.NotEmpty(vm.CustomerCare.TaskText);
        await Task.CompletedTask.ConfigureAwait(true);
    }, compact);

    [Fact]
    public Task ATagBoxTooMany_IsNotTicked() => this.ShowAsync(1280, async (vm, window, view) =>
    {
        Button filter = Find<Button>(view, "BookFilterButton");
        Press(window, filter);
        Control panel = (Control)((Flyout)filter.Flyout!).Content!;
        CheckBox[] boxes = [.. Find<ItemsControl>(panel, "BookTagChoices").GetVisualDescendants().OfType<CheckBox>()];
        Assert.Equal(CustomerBookViewModel.MaxTags + 1, boxes.Length);

        foreach (CheckBox box in boxes)
        {
            Toggle(window, box);
        }

        Assert.All(boxes[..CustomerBookViewModel.MaxTags], static b => Assert.True(b.IsChecked));
        Assert.False(boxes[^1].IsChecked);
        Assert.Equal(CustomerBookViewModel.MaxTags, this._book.Requests[^1].Request.TagIds.Count);
        Assert.True(Find<TextBlock>(panel, "BookLimitNotice").IsEffectivelyVisible);

        Toggle(window, boxes[0]);

        Assert.False(boxes[0].IsChecked);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task OnAPhone_TheFilterIconStandsInTheMiddle() => this.ShowAsync(390, async (vm, window, view) =>
    {
        Button filter = Find<Button>(view, "BookFilterButton");
        PathIcon icon = filter.GetVisualDescendants().OfType<PathIcon>().Single();

        Point middle = icon.TranslatePoint(new Point(icon.Bounds.Width / 2, 0), filter)!.Value;

        Assert.Equal(filter.Bounds.Width / 2, middle.X, 1.0);
        await Task.CompletedTask.ConfigureAwait(true);
    }, compact: true);

    [Fact]
    public Task TheAddForm_IsFilledAndSentWithEnter_AndEscapeClosesIt() => this.ShowAsync(1280, async (vm, window, view) =>
    {
        Press(window, Find<Button>(view, "BookAddButton"));
        TextBox name = Find<TextBox>(view, "CustomerAddName");
        Assert.Equal("Tên", AutomationProperties.GetName(name));
        _ = name.Focus();
        window.KeyTextInput("Cô Mai");
        TextBox phone = Find<TextBox>(view, "CustomerAddPhone");
        _ = phone.Focus();
        window.KeyTextInput("0900000321");
        Assert.False(Find<CustomerDetailsFormView>(view, "CustomerAddDetails").IsEffectivelyVisible);
        Press(window, Find<Button>(view, "CustomerAddMore"));
        Assert.True(Find<CustomerDetailsFormView>(view, "CustomerAddDetails").IsEffectivelyVisible);

        _ = phone.Focus();
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(("Cô Mai", "0900000321"), (this._book.Added[0].Name, this._book.Added[0].Phone));
        Assert.False(vm.CustomerBook.Add.IsOpen);

        Button opener = Find<Button>(view, "BookAddButton");
        Press(window, opener);
        Border dialog = Find<Border>(view, "CustomerAddDialog");
        Assert.True(InDialog(window, dialog));
        for (int i = 0; i < 10; i++)
        {
            window.KeyPressQwerty(PhysicalKey.Tab, i < 5 ? RawInputModifiers.None : RawInputModifiers.Shift);
            Dispatcher.UIThread.RunJobs();
            Assert.True(InDialog(window, dialog), $"focus left after {i + 1}");
        }

        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.False(vm.CustomerBook.Add.IsOpen);
        Assert.False(dialog.IsEffectivelyVisible);
        Assert.Same(opener, window.FocusManager.GetFocusedElement());
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task AThousandCustomers_BuildOnlyWhatIsOnScreen_AndTheEndAsksForMore() => this.RunAsync(1280, async (vm, window, view) =>
    {
        List<CustomerBookRow> many = [.. Enumerable.Range(0, 1000).Select(i => Row(Guid.CreateVersion7(), $"Khách {i}"))];
        CustomerBookKey key = new(many[^1].ContactId, 1);
        this._book.Page = (_, after) => after is null ? new(OpStatus.Ok, many, key, 1001) : new(OpStatus.Ok, [Row(Guid.CreateVersion7(), "Cuối")], null);
        Open(vm);

        ListBox list = Find<ListBox>(view, "BookRows");
        Assert.Equal(1000, vm.CustomerBook.Rows.Count);
        Assert.InRange(list.GetVisualDescendants().OfType<ListBoxItem>().Count(), 1, 60);
        ScrollViewer scroll = list.GetVisualDescendants().OfType<ScrollViewer>().First();
        scroll.Offset = scroll.Offset.WithY(scroll.Extent.Height);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(1001, vm.CustomerBook.Rows.Count);
        Assert.InRange(list.GetVisualDescendants().OfType<ListBoxItem>().Count(), 1, 60);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task OnAPhone_ACustomerIsTwoLines_AndTheRecordCoversTheList() => this.ShowAsync(390, async (vm, window, view) =>
    {
        Assert.False(Find<Border>(view, "BookHeads").IsEffectivelyVisible);
        Control row = Rows(view)[0];
        string[] texts = [.. row.GetVisualDescendants().OfType<TextBlock>().Where(static t => t.IsEffectivelyVisible).Select(static t => t.Text ?? string.Empty)];
        Assert.Contains("Lan", texts);
        Assert.Contains("Báo giá · Tôi", texts);
        Assert.DoesNotContain("•••567", texts);
        Assert.DoesNotContain("2 lần", texts);

        // Three views fit the narrowest phone.
        Button third = Find<Button>(view, "BookViewButton");
        Assert.True(third.TranslatePoint(new Point(third.Bounds.Width, 0), window)!.Value.X <= 390);

        Tap(Items(view)[0]);

        Assert.True(vm.Customers.Record.IsOpen);
        Assert.False(Find<CustomerBookView>(view, null).IsEffectivelyVisible);
        await Task.CompletedTask.ConfigureAwait(true);
    }, compact: true);

    [Theory]
    [InlineData("list")]
    [InlineData("filter")]
    [InlineData("add")]
    [InlineData("record")]
    [InlineData("offline")]
    [InlineData("edit")]
    public Task OnAPhone_EverythingToPressIsTallEnough(string page) => this.ShowAsync(390, async (vm, window, view) =>
    {
        Control root = view;
        if (page == "offline")
        {
            this._book.Status = OpStatus.Unavailable;
            vm.CustomerBook.RetryCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(Find<Button>(view, "BookRetryButton").IsEffectivelyVisible);
        }

        if (page == "filter")
        {
            Button filter = Find<Button>(view, "BookFilterButton");
            Assert.Null(filter.Flyout);
            Press(window, filter);
            Assert.True(vm.FilterSheet.IsCustomerBook);
            root = PhoneSheet.Show(vm);
        }
        else if (page == "add")
        {
            Press(window, Find<Button>(view, "BookAddButton"));
            Press(window, Find<Button>(view, "CustomerAddMore"));
        }
        else if (page is "record" or "edit")
        {
            Tap(Items(view)[1]);
            if (page == "edit")
            {
                Press(window, view.GetVisualDescendants().OfType<Button>().Single(static b => b.Name == "CustomerDetailsEdit"));
            }
        }

        Dispatcher.UIThread.RunJobs();
        Control[] pressed = [.. root.GetVisualDescendants().OfType<Control>()
            .Where(static c => c is Button or TextBox or ComboBox or ListBoxItem && c.IsEffectivelyVisible && c.TemplatedParent is null or ListBox)];
        Assert.NotEmpty(pressed);
        Assert.All(pressed, static c => Assert.True(c.Bounds.Height >= 44, $"{c.Name} {AutomationProperties.GetName(c)}: {c.Bounds.Height}"));
        await Task.CompletedTask.ConfigureAwait(true);
    }, compact: true);

    [Theory]
    [InlineData(1280, false)]
    [InlineData(390, true)]
    public Task TheColleaguePicker_ReadsItsSecondPageAtItsEnd_WithoutTyping(int width, bool compact)
    {
        PagedDirectory directory = null!;
        return this.ShowAsync(width, async (vm, window, view) =>
        {
            Control panel = OpenColleaguePicker(vm, window, view, width);
            ItemsControl colleagues = Find<ItemsControl>(panel, "BookColleagues");
            Assert.Equal(PagedDirectory.PageSize, colleagues.ItemCount);

            ScrollViewer scroll = Find<ScrollViewer>(panel, "BookColleagueScroll");
            scroll.ScrollToEnd();
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(PagedDirectory.PageSize * 2, colleagues.ItemCount);
            Assert.Equal([string.Empty, string.Empty], directory.Requests);
            await Task.CompletedTask.ConfigureAwait(true);
        }, compact, session => directory = new PagedDirectory(session));
    }

    [Theory]
    [InlineData("desktop", 1280, false)]
    [InlineData("phone390", 390, true)]
    public Task TheColleaguePicker_SaysLoadingFailureAndNoMatch(string device, int width, bool compact)
    {
        PagedDirectory directory = null!;
        TaskCompletionSource answer = null!;
        return this.ShowAsync(width, async (vm, window, view) =>
        {
            Control panel = OpenColleaguePicker(vm, window, view, width);
            Window shown = (Window)TopLevel.GetTopLevel(compact ? panel : view)!;
            shown.SetRenderScaling(2);
            MemberSearchStatusView status = Find<MemberSearchStatusView>(panel, null);
            bool Says(string text) => status.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == text);
            void Draw(string state)
            {
                status.BringIntoView();
                Dispatcher.UIThread.RunJobs();
                ViewPictures.Save(shown, $"book-{device}-colleagues-{state}");
            }

            Assert.True(Says(this._loc.MemberSearchLoading));
            Draw("loading");

            directory.Failing = true;
            Task first = vm.CustomerBook.Search.Settled;
            answer.SetResult();
            await first.ConfigureAwait(true);
            Dispatcher.UIThread.RunJobs();

            Assert.True(Says(this._loc.MemberSearchFailed));
            Assert.False(Says(this._loc.MemberSearchLoading));
            Assert.False(Says(this._loc.MemberSearchNoMatches));
            Draw("failed");

            directory.Failing = false;
            Press(shown, status.GetVisualDescendants().OfType<Button>().Single(static b => b.IsEffectivelyVisible));
            Assert.Equal(PagedDirectory.PageSize, Find<ItemsControl>(panel, "BookColleagues").ItemCount);
            Assert.False(Says(this._loc.MemberSearchFailed));

            Find<TextBox>(panel, "BookColleagueSearch").Text = "khong co ai";
            Dispatcher.UIThread.RunJobs();
            this._time.Advance(MemberSearch.Debounce);
            await vm.CustomerBook.Search.Settled.ConfigureAwait(true);
            Dispatcher.UIThread.RunJobs();

            Assert.True(Says(this._loc.MemberSearchNoMatches));
            Assert.Equal(0, Find<ItemsControl>(panel, "BookColleagues").ItemCount);
            Draw("empty");
        }, compact, session =>
        {
            directory = new PagedDirectory(session);
            answer = directory.Hold(string.Empty);
        });
    }

    // The filter, in its flyout or in the sheet of a phone, with "a colleague" chosen.
    private static Control OpenColleaguePicker(WorkspaceViewModel vm, Window window, Control view, int width)
    {
        Button filter = Find<Button>(view, "BookFilterButton");
        Press(window, filter);
        Control panel = filter.Flyout is Flyout flyout ? (Control)flyout.Content! : PhoneSheet.Show(vm, width, 720);
        Button colleague = Find<ItemsControl>(panel, "BookChargeChoices").GetVisualDescendants().OfType<Button>().Last();
        Press((Window)TopLevel.GetTopLevel(colleague)!, colleague);
        return panel;
    }

    // A book of thirty customers, and the pictures of the screen for a pull request.
    [Theory]
    [InlineData("desktop", 1280, false)]
    [InlineData("phone390", 390, true)]
    public async Task ABookOfThirtyCustomers_IsDrawn(string device, int width, bool compact)
        => _ = await SharedHeadlessSession.Instance.Dispatch(async () =>
        {
            FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 29, 3, 0, 0, TimeSpan.Zero));
            WorkspaceViewModel vm = new(new FakeWorkspaceSession(time), new UIDispatcher(), this._loc, new FakeFilePickerService(), time);
            await using (vm.ConfigureAwait(true))
            {
                vm.Navigation.IsCompactLayout = compact;
                await vm.InitializeAsync().ConfigureAwait(true);
                (CustomerSectionView view, Window window) = Host(vm, width, 720);
                try
                {
                    Open(vm);
                    Assert.Equal(30, vm.CustomerBook.Rows.Count);
                    Assert.Equal("30 khách", vm.CustomerBook.CountText);
                    ViewPictures.Save(window, $"book-{device}-table");

                    Button filter = Find<Button>(view, "BookFilterButton");
                    Press(window, filter);
                    FilterSheetView? sheet = compact ? PhoneSheet.Show(vm, width, 720) : null;
                    Window shown = sheet is null ? window : (Window)TopLevel.GetTopLevel(sheet)!;
                    ViewPictures.Save(shown, $"book-{device}-filter");
                    ScrollViewer scroll = Find<ScrollViewer>(sheet ?? (Control)((Flyout)filter.Flyout!).Content!, "BookFilterScroll");
                    scroll.Offset = new Vector(0, scroll.Extent.Height);
                    Dispatcher.UIThread.RunJobs();
                    ViewPictures.Save(shown, $"book-{device}-filter-end");
                    filter.Flyout?.Hide();
                    vm.FilterSheet.CloseCommand.Execute(null);
                    Dispatcher.UIThread.RunJobs();

                    Press(window, Find<Button>(view, "BookAddButton"));
                    ViewPictures.Save(window, $"book-{device}-add-closed");
                    Press(window, Find<Button>(view, "CustomerAddMore"));
                    ViewPictures.Save(window, $"book-{device}-add");
                    vm.CustomerBook.Add.CloseCommand.Execute(null);
                    Dispatcher.UIThread.RunJobs();

                    vm.CustomerBook.OpenCommand.Execute(vm.CustomerBook.Rows.First(static r => r.Name == "Anh Minh Đức"));
                    Dispatcher.UIThread.RunJobs();
                    Assert.False(vm.Customers.Record.HasConversation);
                    ViewPictures.Save(window, $"book-{device}-record");
                }
                finally
                {
                    window.Close();
                }
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(true);

    private static CustomerBookRow Row(Guid contact, string name) => new()
    {
        ContactId = contact,
        Name = name,
        MaskedPhone = "•••567",
        Channels = [ChannelKind.ZaloPersonal],
        StageId = FakeCustomerCareClient.Quoting,
        AssigneeIds = [ChannelSessionFixture.Me],
        TimesBought = 2,
        LastPurchaseAtUtc = s_now.AddDays(-30),
        LastMessageAtUtc = s_now.AddHours(-1),
    };

    private static string[] Written(ComboBox box)
        => [.. box.GetVisualDescendants().OfType<TextBlock>()
            .Where(static t => t.IsEffectivelyVisible && t.Name != "PlaceholderTextBlock").Select(static t => t.Text ?? string.Empty)];

    private static bool InDialog(Window window, Control dialog)
        => window.FocusManager.GetFocusedElement() is Visual focused && (focused == dialog || dialog.IsVisualAncestorOf(focused));

    private static (CustomerSectionView View, Window Window) Host(WorkspaceViewModel vm, double width, double height)
    {
        CustomerSectionView view = new() { DataContext = vm };
        Window window = new() { Width = width, Height = height, Content = view };
        _ = window.Themed();
        Uri styles = new("avares://Nx.UI.Components/Themes/ControlStyles.axaml");
        window.Styles.Add(new StyleInclude(styles) { Source = styles });
        window.SetRenderScaling(2);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (view, window);
    }

    private static void Open(WorkspaceViewModel vm)
    {
        vm.Customers.ShowBookCommand.Execute(null);
        vm.SwitchSectionCommand.Execute(WorkspaceSection.Crm);
        Dispatcher.UIThread.RunJobs();
    }

    private static T Find<T>(Control root, string? name)
        where T : Control
        => root.GetVisualDescendants().OfType<T>().First(c => name is null || c.Name == name);

    private static ListBoxItem[] Items(Control view)
        => [.. Find<ListBox>(view, "BookRows").GetVisualDescendants().OfType<ListBoxItem>().OrderBy(static i => i.Bounds.Y)];

    private static Control[] Rows(Control view)
        => [.. Items(view).Select(static i => (Control)i.GetVisualDescendants().OfType<Border>().First(static b => b.Classes.Contains("row")))];

    private static bool Cell(Control row, string name)
        => row.GetVisualDescendants().OfType<TextBlock>().First(t => t.Classes.Contains(name)).IsEffectivelyVisible;

    private static void Toggle(Window window, CheckBox box)
    {
        _ = box.Focus();
        window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Press(Window window, Button button)
    {
        _ = button.Focus();
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Click(Window window, Control target)
    {
        Point at = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Tap(Control target)
    {
        target.RaiseEvent(new TappedEventArgs(InputElement.TappedEvent, null!) { Source = target });
        Dispatcher.UIThread.RunJobs();
    }

    private Task ShowAsync(
        int width,
        Func<WorkspaceViewModel, Window, Control, Task> test,
        bool compact = false,
        Action<IWorkspaceSession>? arrange = null)
        => this.RunAsync(width, async (vm, window, view) =>
        {
            Open(vm);
            await test(vm, window, view).ConfigureAwait(true);
        }, compact, arrange);

    // With arrange the member may also hand customers out, and so chooses a colleague.
    private Task RunAsync(
        int width,
        Func<WorkspaceViewModel, Window, Control, Task> test,
        bool compact = false,
        Action<IWorkspaceSession>? arrange = null)
        => SharedHeadlessSession.Instance.Dispatch(async () =>
        {
            this._book.Customers.Add(Row(ChannelVmFixture.Contact, "Lan") with { ConversationId = ChannelVmFixture.Room });
            this._book.Customers.Add(Row(s_minh, "Minh") with { LastMessageAtUtc = null });
            string[] rights = arrange is null
                ? [OmnichannelPermissions.Read, OmnichannelPermissions.Handle]
                : [OmnichannelPermissions.Read, OmnichannelPermissions.Handle, OmnichannelPermissions.Assign];
            IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.Create(rights), withConnection: true);
            arrange?.Invoke(session);
            _ = session.CustomerBook.Returns(this._book);
            _ = session.CustomerCareClient.Returns(this._care);
            _ = session.LoadOmnichannelTagsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>(
                [.. Enumerable.Range(1, CustomerBookViewModel.MaxTags + 1)
                    .Select(static i => new ConversationLabelItem { LabelId = Guid.CreateVersion7(), Name = $"T{i:00}", SortOrder = i })]));
            WorkspaceViewModel vm = new(session, new FakeSynchronousUIDispatcher(), this._loc, new FakeFilePickerService(), this._time);
            await using (vm.ConfigureAwait(true))
            {
                vm.Navigation.IsCompactLayout = compact;
                await vm.InitializeAsync().ConfigureAwait(true);
                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                (CustomerSectionView view, Window window) = Host(vm, width, 720);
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
