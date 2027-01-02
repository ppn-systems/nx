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
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Contracts.Omnichannel.Deals;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Customers;
using Nx.UI.ViewModels.Workspace.Filters;
using Xunit;

namespace Nx.UI.Tests.Omnichannel.Customers;

/// <summary>The book of all customers, driven through the workspace so that every wire to it is under test.</summary>
public sealed partial class CustomerBookViewModelTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_minh = Guid.Parse("01930000-0000-7000-8000-00000000e302");
    private static readonly Guid s_colleague = Guid.Parse("01930000-0000-7000-8000-00000000f109");
    private static readonly Guid s_vip = Guid.Parse("01930000-0000-7000-8000-00000000f201");
    private static readonly Guid s_account = Guid.Parse("01930000-0000-7000-8000-00000000f301");

    private readonly FakeTimeProvider _time = new(s_now);
    private readonly FakeCustomerCareClient _care = new();
    private readonly FakeCustomerBook _book = new();
    private readonly LocalizationService _loc = new();
    private IWorkspaceSession _session = null!;

    private CustomerBookRequest Asked => this._book.Requests[^1].Request;

    private static CustomerBookRow Lan => new()
    {
        ContactId = ChannelVmFixture.Contact,
        Name = "Lan",
        MaskedPhone = "•••567",
        Channels = [ChannelKind.ZaloPersonal],
        StageId = FakeCustomerCareClient.Quoting,
        TagIds = [s_vip],
        AssigneeIds = [ChannelSessionFixture.Me],
        TimesBought = 2,
        LastPurchaseAtUtc = s_now.AddDays(-30),
        LastMessageAtUtc = s_now.AddHours(-1),
        ConversationId = ChannelVmFixture.Room,
    };

    private static CustomerBookRow Minh => new()
    {
        ContactId = s_minh,
        Name = "Minh",
        AssigneeIds = [s_colleague],
        LastMessageAtUtc = s_now.AddYears(-1),
    };

    [Fact]
    public Task TheBook_IsReadOnlyWhileItIsOnScreen() => this.RunAsync(async vm =>
    {
        vm.Customers.ShowBookCommand.Execute(null);
        Assert.Empty(this._book.Requests);

        await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Crm).ConfigureAwait(true);

        _ = Assert.Single(this._book.Requests);
        Assert.Equal(["Lan", "Minh"], Names(vm));
        Assert.Equal(1, this._book.ContactListeners);
        Assert.True(vm.Customers.IsBook);
        Assert.False(vm.Customers.IsList);
        Assert.False(vm.Customers.IsBoard);
        // The list of customers in care stops reading and listening: one listener is the book's, none the list's.
        Assert.Empty(this._care.Requests);
        int listening = this._care.DealListeners;

        await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.InternalChat).ConfigureAwait(true);

        Assert.Equal(0, this._book.ContactListeners);
        Assert.Equal(listening - 1, this._care.DealListeners);

        await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Crm).ConfigureAwait(true);
        Assert.Equal(2, this._book.Requests.Count);

        vm.Customers.ShowListCommand.Execute(null);

        Assert.Equal(0, this._book.ContactListeners);
        Assert.True(vm.Customers.IsList);
        Assert.NotEmpty(this._care.Requests);
    });

    [Fact]
    public Task WithoutTheRight_NothingIsAsked() => this.RunAsync(
        async vm =>
        {
            vm.Customers.ShowBookCommand.Execute(null);
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Crm).ConfigureAwait(true);

            Assert.False(vm.CustomerBook.IsAvailable);
            Assert.Empty(this._book.Requests);
        },
        permissions: []);

    [Fact]
    public Task AddingNeedsTheRightToHandle() => this.RunAsync(
        vm =>
        {
            this.Show(vm);
            Assert.True(vm.CustomerBook.IsAvailable);
            Assert.False(vm.CustomerBook.CanAdd);

            vm.CustomerBook.OpenAddCommand.Execute(null);

            Assert.False(vm.CustomerBook.Add.IsOpen);
            return Task.CompletedTask;
        },
        permissions: [OmnichannelPermissions.Read]);

    [Fact]
    public Task ARow_SaysWhatTheListShows_AndItsNameForAScreenReaderHoldsNoNumber() => this.RunAsync(vm =>
    {
        this.Show(vm);

        CustomerBookRowViewModel lan = vm.CustomerBook.Rows[0];
        Assert.Equal("•••567", lan.Phone);
        Assert.Equal("Báo giá", lan.StageCaption);
        Assert.Equal("VIP", lan.TagsText);
        Assert.Equal("Tôi", lan.PersonText);
        Assert.Equal("2 lần", lan.BoughtText);
        Assert.Equal("Z", lan.ChannelBadgeText);
        Assert.Equal("Báo giá · Tôi", lan.SecondLine);
        Assert.DoesNotContain("567", lan.AccessibleName, StringComparison.Ordinal);
        Assert.Contains("Lan", lan.AccessibleName, StringComparison.Ordinal);
        Assert.Contains("Báo giá", lan.AccessibleName, StringComparison.Ordinal);

        // A colleague is named as the directory names them; a year back keeps its year.
        CustomerBookRowViewModel minh = vm.CustomerBook.Rows[1];
        Assert.Equal("Anh Tuấn", minh.PersonText);
        Assert.False(minh.HasStage);
        Assert.Equal("Anh Tuấn", minh.SecondLine);
        Assert.EndsWith("/2025", minh.LastMessageText, StringComparison.Ordinal);
        return Task.CompletedTask;
    });

    [Fact]
    public Task TheCount_SaysWhenThereAreMore() => this.RunAsync(vm =>
    {
        this._book.Page = (_, _) => new(OpStatus.Ok, [Lan], null, 1000, TotalIsMore: true);
        this.Show(vm);

        Assert.Equal("1.000+ khách", vm.CustomerBook.CountText);
        return Task.CompletedTask;
    });

    [Fact]
    public Task TypingAsksOnceAfterAPause_WithTheLettersAsTheyWere() => this.RunAsync(async vm =>
    {
        this.Show(vm);
        this._book.Requests.Clear();

        vm.CustomerBook.SearchText = "Ngu";
        this._time.Advance(TimeSpan.FromMilliseconds(100));
        vm.CustomerBook.SearchText = "Nguyễn ";
        Assert.Empty(this._book.Requests);
        this._time.Advance(TimeSpan.FromMilliseconds(300));
        await UntilAsync(() => this._book.Requests.Count > 0).ConfigureAwait(true);

        Assert.Equal("Nguyễn", Assert.Single(this._book.Requests).Request.Text);
    });

    [Fact]
    public Task AnAnswerToAnOlderQuestion_NeverLands() => this.RunAsync(async vm =>
    {
        TaskCompletionSource hold = new();
        this._book.HoldPage = hold;
        this.Show(vm);
        Assert.False(vm.CustomerBook.IsLoading);

        this._book.Page = (_, _) => new(OpStatus.Ok, [Minh], null, 1);
        vm.CustomerBook.PhoneChoices[1].SelectCommand.Execute(null);
        Assert.Equal(["Minh"], Names(vm));

        hold.SetResult();
        await Task.Yield();

        Assert.Equal(["Minh"], Names(vm));
    });

    [Fact]
    public Task TypingDropsTheAnswerUnderWay() => this.RunAsync(async vm =>
    {
        TaskCompletionSource hold = new();
        this._book.HoldPage = hold;
        this.Show(vm);

        vm.CustomerBook.SearchText = "Mi";
        hold.SetResult();
        await Task.Yield();

        Assert.Empty(vm.CustomerBook.Rows);
    });

    [Fact]
    public Task EveryFilter_IsAskedForAsItWasChosen() => this.RunAsync(async vm =>
    {
        this._book.Accounts.Add(new(s_account, "Zalo bán hàng"));
        this._book.Accounts.Add(new(Guid.CreateVersion7(), "Trang"));
        this.Show(vm);
        CustomerBookViewModel book = vm.CustomerBook;

        Choose(book.StepChoices, "Báo giá");
        Assert.Equal(FakeCustomerCareClient.Quoting, this.Asked.StageId);
        Choose(book.TagChoices, "VIP");
        Assert.Equal([s_vip], this.Asked.TagIds);
        Choose(book.TagChoices, "VIP");
        Assert.Empty(this.Asked.TagIds);
        Choose(book.TagChoices, "VIP");
        Choose(book.Assignee.Choices, "Tôi");
        Assert.Equal(ChannelSessionFixture.Me, this.Asked.AssigneeMemberId);
        Choose(book.Assignee.Choices, "Chưa ai");
        Assert.Equal((Guid.Empty, true), (this.Asked.AssigneeMemberId, this.Asked.Unassigned));
        Choose(book.PhoneChoices, "Có số");
        Assert.Equal(InboxPhoneFilter.WithPhone, this.Asked.Phone);
        Choose(book.PhoneChoices, "Chưa có số");
        Assert.Equal(InboxPhoneFilter.WithoutPhone, this.Asked.Phone);
        Choose(book.BoughtChoices, "Đã mua");
        Assert.Equal(CustomerBoughtFilter.Bought, this.Asked.Bought);
        Choose(book.BoughtChoices, "Chưa mua");
        Assert.Equal(CustomerBoughtFilter.NotBought, this.Asked.Bought);
        Choose(book.AccountChoices, "Zalo bán hàng");
        Assert.Equal([s_account], this.Asked.ChannelAccountIds);

        // Seven things narrow the question: step, tag, nobody, phone, bought, account, and then the dates.
        Choose(book.Dates.Choices, "Hôm nay");
        Assert.Equal(7, book.ChoiceCount);
        Assert.Equal("Lọc, đang chọn 7", book.FilterName);
        DateTimeOffset midnight = Midnight(this._time, 0);
        Assert.Equal((midnight.ToUnixTimeMilliseconds(), Midnight(this._time, 1).ToUnixTimeMilliseconds()), (this.Asked.AddedFromUnixMs, this.Asked.AddedToUnixMs));
        Choose(book.Dates.Choices, "7 ngày");
        Assert.Equal(Midnight(this._time, -6).ToUnixTimeMilliseconds(), this.Asked.AddedFromUnixMs);
        Choose(book.Dates.Choices, "30 ngày");
        Assert.Equal(Midnight(this._time, -29).ToUnixTimeMilliseconds(), this.Asked.AddedFromUnixMs);
        Choose(book.Dates.Choices, "Chọn ngày");
        Assert.True(book.Dates.IsRange);
        book.Dates.FromDate = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Unspecified);
        book.Dates.ToDate = new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Unspecified);
        Assert.Equal(
            TimeSpan.FromDays(2),
            TimeSpan.FromMilliseconds(this.Asked.AddedToUnixMs - this.Asked.AddedFromUnixMs));

        book.ClearFiltersCommand.Execute(null);

        Assert.Equal(new CustomerBookRequest(), this.Asked with { TagIds = [], ChannelAccountIds = [] });
        Assert.Empty(this.Asked.TagIds);
        Assert.Empty(this.Asked.ChannelAccountIds);
        Assert.False(book.HasChoices);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task AMemberIsFoundAndChosen_OnlyBySomebodyWhoAssigns() => this.RunAsync(
        async vm =>
        {
            this.Show(vm);
            Choose(vm.CustomerBook.Assignee.Choices, "Đồng nghiệp");
            Assert.True(vm.CustomerBook.Assignee.IsPickingMember);
            await vm.CustomerBook.Assignee.Search.Settled.ConfigureAwait(true);

            Choose(vm.CustomerBook.Assignee.Members, "Anh Tuấn");

            Assert.Equal(s_colleague, this.Asked.AssigneeMemberId);
            Assert.False(vm.CustomerBook.Assignee.IsPickingMember);
            Assert.Contains(vm.CustomerBook.Assignee.Choices, c => c.IsSelected && c.Text == "Anh Tuấn");

            // The right goes: the member cannot narrow any more.
            this.Grant(OmnichannelPermissions.Read, OmnichannelPermissions.Handle);

            Assert.Equal(Guid.Empty, this.Asked.AssigneeMemberId);
            Assert.DoesNotContain(vm.CustomerBook.Assignee.Choices, c => c.Text == "Đồng nghiệp");
        },
        permissions: [OmnichannelPermissions.Read, OmnichannelPermissions.Handle, OmnichannelPermissions.Assign]);

    [Fact]
    public Task AtMostTenTagsAreChosen() => this.RunAsync(vm =>
    {
        _ = this._session.LoadOmnichannelTagsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>(
            [.. Enumerable.Range(0, 11).Select(i => new ConversationLabelItem { LabelId = Guid.CreateVersion7(), Name = $"T{i}", SortOrder = i })]));
        this.Show(vm);
        foreach (int i in Enumerable.Range(0, 11))
        {
            Choose(vm.CustomerBook.TagChoices, $"T{i}");
        }

        Assert.Equal(10, this.Asked.TagIds.Count);
        Assert.Equal("Chỉ chọn được 10 thẻ", vm.CustomerBook.LimitNotice);
        return Task.CompletedTask;
    });

    [Fact]
    public Task AHeadOrders_AndTheSameHeadTurnsAround() => this.RunAsync(vm =>
    {
        this.Show(vm);
        CustomerBookViewModel book = vm.CustomerBook;

        book.OrderByCommand.Execute(CustomerBookOrder.Name);
        Assert.Equal((CustomerBookOrder.Name, true), (this.Asked.Order, this.Asked.Ascending));
        Assert.Equal("Khách, tăng dần", book.CustomerHeadName);
        book.OrderByCommand.Execute(CustomerBookOrder.Name);
        Assert.Equal((CustomerBookOrder.Name, false), (this.Asked.Order, this.Asked.Ascending));
        book.OrderByCommand.Execute(CustomerBookOrder.TimesBought);
        Assert.Equal((CustomerBookOrder.TimesBought, false), (this.Asked.Order, this.Asked.Ascending));
        book.OrderByCommand.Execute(CustomerBookOrder.LastPurchase);
        Assert.Equal((CustomerBookOrder.LastPurchase, false), (this.Asked.Order, this.Asked.Ascending));

        // The newest message first, only.
        book.OrderByCommand.Execute(CustomerBookOrder.LastMessage);
        book.OrderByCommand.Execute(CustomerBookOrder.LastMessage);
        Assert.Equal((CustomerBookOrder.LastMessage, false), (this.Asked.Order, this.Asked.Ascending));

        Choose(book.OrderChoices, "Thêm đã lâu");
        Assert.Equal((CustomerBookOrder.Added, true), (this.Asked.Order, this.Asked.Ascending));
        return Task.CompletedTask;
    });

    [Fact]
    public Task TheNextPage_ComesOnce_AndALateOneIsDropped() => this.RunAsync(async vm =>
    {
        CustomerBookKey key = new(ChannelVmFixture.Contact, 1);
        this._book.Page = (_, after) => after is null ? new(OpStatus.Ok, [Lan], key, 2) : new(OpStatus.Ok, [Lan, Minh], null);
        this.Show(vm);
        TaskCompletionSource hold = new();
        this._book.HoldPage = hold;

        Task first = vm.CustomerBook.LoadMoreCommand.ExecuteAsync(null);
        await vm.CustomerBook.LoadMoreCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.Equal(2, this._book.Requests.Count);
        hold.SetResult();
        await first.ConfigureAwait(true);

        // The customer of both pages is one row, and nothing is asked past the end.
        Assert.Equal(["Lan", "Minh"], Names(vm));
        await vm.CustomerBook.LoadMoreCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.Equal(2, this._book.Requests.Count);

        vm.CustomerBook.PhoneChoices[1].SelectCommand.Execute(null);
        TaskCompletionSource late = new();
        this._book.HoldPage = late;
        Task more = vm.CustomerBook.LoadMoreCommand.ExecuteAsync(null);
        this._book.Page = (_, _) => new(OpStatus.Ok, [], null);
        vm.CustomerBook.PhoneChoices[0].SelectCommand.Execute(null);
        late.SetResult();
        await more.ConfigureAwait(true);

        Assert.Empty(vm.CustomerBook.Rows);
    });

    [Fact]
    public Task AFailedRead_SaysSoAndOnlyARetryAsksAgain() => this.RunAsync(async vm =>
    {
        this._book.Status = OpStatus.Unavailable;
        this.Show(vm);

        Assert.True(vm.CustomerBook.IsOffline);
        this._book.Status = OpStatus.Ok;
        await vm.CustomerBook.RetryCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.False(vm.CustomerBook.IsOffline);
        Assert.Equal(["Lan", "Minh"], Names(vm));
    });

    [Fact]
    public Task AFailedNextPage_IsNotAskedForAgain_UntilARetry() => this.RunAsync(async vm =>
    {
        CustomerBookKey key = new(ChannelVmFixture.Contact, 1);
        this._book.Page = (_, after) => after is null ? new(OpStatus.Ok, [Lan], key, 2) : new(OpStatus.Unavailable, [], null);
        this.Show(vm);

        await vm.CustomerBook.LoadMoreCommand.ExecuteAsync(null).ConfigureAwait(true);
        await vm.CustomerBook.LoadMoreCommand.ExecuteAsync(null).ConfigureAwait(true);

        // The end of the list is reached on every pass of the layout: only the retry asks again.
        Assert.Equal(2, this._book.Requests.Count);
        Assert.True(vm.CustomerBook.IsOffline);
        Assert.Equal(["Lan"], Names(vm));
    });

    [Fact]
    public Task AChosenTagThatIsGone_NarrowsNoLonger() => this.RunAsync(vm =>
    {
        this.Show(vm);
        Choose(vm.CustomerBook.TagChoices, "VIP");
        Assert.Equal([s_vip], this.Asked.TagIds);

        IReadOnlyList<ConversationLabelItem> left = [];
        this._session.OmnichannelTagsChanged += Raise.Event<Action<IReadOnlyList<ConversationLabelItem>>>(left);

        Assert.Empty(this.Asked.TagIds);
        Assert.False(vm.CustomerBook.HasChoices);
        return Task.CompletedTask;
    });

    [Fact]
    public Task AForbiddenRead_IsNotCalledOffline() => this.RunAsync(vm =>
    {
        this._book.Status = OpStatus.Forbidden;
        this.Show(vm);

        Assert.True(vm.CustomerBook.IsRefused);
        Assert.False(vm.CustomerBook.IsOffline);
        return Task.CompletedTask;
    });

    [Fact]
    public Task NothingFound_IsSaidOtherThanNobody() => this.RunAsync(vm =>
    {
        this._book.Customers.Clear();
        this.Show(vm);
        Assert.True(vm.CustomerBook.IsEmpty);

        vm.CustomerBook.PhoneChoices[1].SelectCommand.Execute(null);

        Assert.True(vm.CustomerBook.IsNothingFound);
        Assert.False(vm.CustomerBook.IsEmpty);
        return Task.CompletedTask;
    });

    [Fact]
    public Task APush_ChangesTheRowInPlace() => this.RunAsync(vm =>
    {
        this.Show(vm);
        CustomerBookRowViewModel lan = vm.CustomerBook.Rows[0];
        this._book.Page = (_, _) => new(OpStatus.Unavailable, [], null);

        this._book.PushContact(ChannelVmFixture.Contact, "Lan Phạm", "0900000999");
        Assert.Equal(("Lan Phạm", "•••999"), (lan.Name, lan.Phone));
        this._care.PushDeal(new(Guid.CreateVersion7(), ChannelVmFixture.Contact, FakeCustomerCareClient.New, string.Empty, null, DealOutcome.Open, DealLostReason.None, null, 2));
        Assert.Equal("Mới", lan.StageCaption);
        this._session.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(Pushed(s_now));

        Assert.Equal("10:00", this.Local(lan.LastMessageText, s_now));
        Assert.Same(lan, vm.CustomerBook.Rows[0]);
        Assert.Equal(2, vm.CustomerBook.Rows.Count);
        return Task.CompletedTask;
    });

    [Fact]
    public Task WhatWasPushedDuringARead_WinsOverWhatTheReadAnswers() => this.RunAsync(async vm =>
    {
        TaskCompletionSource hold = new();
        this._book.HoldPage = hold;
        this.Show(vm);
        Assert.Empty(vm.CustomerBook.Rows);

        this._book.PushContact(ChannelVmFixture.Contact, "Lan Phạm", "0900000999");
        this._care.PushDeal(new(Guid.CreateVersion7(), ChannelVmFixture.Contact, FakeCustomerCareClient.New, string.Empty, null, DealOutcome.Open, DealLostReason.None, null, 2));
        this._book.Page = (_, _) => new(OpStatus.Unavailable, [], null);
        hold.SetResult();
        await Task.Yield();

        CustomerBookRowViewModel lan = vm.CustomerBook.Rows[0];
        Assert.Equal(("Lan Phạm", "•••999", "Mới"), (lan.Name, lan.Phone, lan.StageCaption));
    });

    [Fact]
    public Task APushBeforeARead_DoesNotComeBackOverIt() => this.RunAsync(async vm =>
    {
        this.Show(vm);
        this._book.PushContact(ChannelVmFixture.Contact, "Lan Phạm", "0900000999");

        // The next read says what the server holds now.
        await vm.CustomerBook.RetryCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal("Lan", vm.CustomerBook.Rows[0].Name);
    });

    [Fact]
    public Task AChangedCustomer_IsReadAgainAtMostOnceInTwoSeconds() => this.RunAsync(async vm =>
    {
        this.Show(vm);
        this._book.Requests.Clear();
        this._book.Page = (_, _) => new(OpStatus.Ok, [Lan with { TimesBought = 3 }], null);
        CustomerDeal won = new(Guid.CreateVersion7(), ChannelVmFixture.Contact, FakeCustomerCareClient.New, string.Empty, null, DealOutcome.Won, DealLostReason.None, s_now, 2);

        this._care.PushDeal(won);
        this._care.PushDeal(won with { Version = 3 });

        _ = Assert.Single(this._book.Requests);
        Assert.Equal("3 lần", vm.CustomerBook.Rows[0].BoughtText);
        // A closed deal stands on no step, and the customers the answer leaves out stay.
        Assert.False(vm.CustomerBook.Rows[0].HasStage);
        Assert.Equal(2, vm.CustomerBook.Rows.Count);
        this._time.Advance(TimeSpan.FromSeconds(2));
        await UntilAsync(() => this._book.Requests.Count == 2).ConfigureAwait(true);
    });

    [Fact]
    public Task CustomersGivenBack_AreReadAgain() => this.RunAsync(vm =>
    {
        this.Show(vm);
        ICustomerAccessWorkspaceSession access = (ICustomerAccessWorkspaceSession)this._session;
        access.CustomerAccessChanged += Raise.Event<Action<bool>>(true);
        Assert.True(vm.CustomerBook.IsRefused);
        Assert.False(vm.CustomerBook.IsLoading);
        this._book.Requests.Clear();

        // Leaving the view and coming back while they are withheld asks nothing.
        vm.SwitchSectionCommand.Execute(WorkspaceSection.Omnichannel);
        vm.SwitchSectionCommand.Execute(WorkspaceSection.Crm);
        Assert.Empty(this._book.Requests);

        access.CustomerAccessChanged += Raise.Event<Action<bool>>(false);

        Assert.False(vm.CustomerBook.IsRefused);
        Assert.Equal(["Lan", "Minh"], Names(vm));
        return Task.CompletedTask;
    });

    [Fact]
    public Task TheGapBetweenRereads_GrowsWithThePagesReadAgain() => this.RunAsync(async vm =>
    {
        this._book.Page = (_, after) => after is null
            ? new(OpStatus.Ok, [Lan], new CustomerBookKey(ChannelVmFixture.Contact, 1, "Lan"))
            : new(OpStatus.Ok, [Minh], null);
        this.Show(vm);
        await vm.CustomerBook.LoadMoreCommand.ExecuteAsync(null).ConfigureAwait(true);
        this._book.Requests.Clear();
        CustomerDeal deal = new(Guid.CreateVersion7(), ChannelVmFixture.Contact, FakeCustomerCareClient.New, string.Empty, null, DealOutcome.Open, DealLostReason.None, s_now, 2);
        CustomerDeal other = deal with { DealId = Guid.CreateVersion7(), ContactId = s_minh };

        this._care.PushDeal(deal);
        this._care.PushDeal(deal with { Version = 3 });
        this._care.PushDeal(other);
        this._time.Advance(TimeSpan.FromSeconds(2));
        await UntilAsync(() => this._book.Requests.Count == 3).ConfigureAwait(true);

        // Two pages were read, so the next read is four seconds off.
        this._care.PushDeal(deal with { Version = 4 });
        this._time.Advance(TimeSpan.FromSeconds(3));
        await Task.Delay(100).ConfigureAwait(true);
        Assert.Equal(3, this._book.Requests.Count);
        this._time.Advance(TimeSpan.FromSeconds(1));
        await UntilAsync(() => this._book.Requests.Count == 4).ConfigureAwait(true);
    });

    private static readonly string[] s_all = [OmnichannelPermissions.Read, OmnichannelPermissions.Handle, OmnichannelPermissions.Assign];

    [Fact]
    public Task LosingTheAssignRight_DropsWhatWasRead_AndReadsAgain() => this.RunAsync(
        vm =>
        {
            this.Show(vm);
            TaskCompletionSource hold = new();
            this._book.HoldPage = hold;
            vm.CustomerBook.RetryCommand.Execute(null);
            _ = this._book.Customers.RemoveAll(static c => c.ContactId == s_minh);
            this._book.Requests.Clear();

            this.Grant(OmnichannelPermissions.Read, OmnichannelPermissions.Handle);

            _ = Assert.Single(this._book.Requests);
            Assert.Equal(["Lan"], Names(vm));
            Assert.Equal("1 khách", vm.CustomerBook.CountText);

            // The read of before still holds both.
            hold.SetResult();
            Assert.Equal(["Lan"], Names(vm));
            return Task.CompletedTask;
        },
        s_all);

    [Fact]
    public Task LosingTheAssignRight_AlsoEmptiesABookThatIsNotOnScreen() => this.RunAsync(
        vm =>
        {
            this.Show(vm);
            vm.SwitchSectionCommand.Execute(WorkspaceSection.Omnichannel);
            this._book.Requests.Clear();

            this.Grant(OmnichannelPermissions.Read, OmnichannelPermissions.Handle);

            Assert.Empty(vm.CustomerBook.Rows);
            Assert.Equal(string.Empty, vm.CustomerBook.CountText);
            Assert.Empty(this._book.Requests);
            return Task.CompletedTask;
        },
        s_all);

    [Theory]
    [InlineData(OpStatus.NotFound, false)]
    [InlineData(OpStatus.Unavailable, false)]
    [InlineData(OpStatus.Ok, true)]
    [InlineData(OpStatus.Invalid, true)]
    public Task LosingTheAssignRight_ClosesARecordThatIsNotTheMembers(OpStatus seen, bool stays) => this.RunAsync(
        vm =>
        {
            this.Show(vm);
            vm.CustomerBook.OpenCommand.Execute(vm.CustomerBook.Rows[1]);
            this._book.Details = new(seen, this._book.Details.Details);

            this.Grant(OmnichannelPermissions.Read, OmnichannelPermissions.Handle);

            Assert.Equal(stays, vm.Customers.Record.IsOpen);
            return Task.CompletedTask;
        },
        s_all);

    [Fact]
    public Task ACustomerThatMovedToTheFront_IsUpdatedAndMovedFromTheFirstPage() => this.RunAsync(async vm =>
    {
        CustomerBookRow tu = Lan with { ContactId = Guid.CreateVersion7(), Name = "Tú", ConversationId = Guid.Empty };
        CustomerBookKey next = new(tu.ContactId, 1, "Tú");
        bool moved = false;
        this._book.Page = (_, after) => after is null
            ? new(OpStatus.Ok, moved ? [Minh with { TimesBought = 5 }, Lan, tu] : [Lan, tu], next, 3)
            : new(OpStatus.Ok, moved ? [] : [Minh], null);
        this.Show(vm);
        await vm.CustomerBook.LoadMoreCommand.ExecuteAsync(null).ConfigureAwait(true);
        this._book.Requests.Clear();
        moved = true;

        this._care.PushDeal(Won(s_minh));

        // Its old page, then the first one, and no more.
        Assert.Equal([next, null], this._book.Requests.Select(static r => r.After));
        Assert.Equal(["Minh", "Lan", "Tú"], Names(vm));
        Assert.Equal("5 lần", vm.CustomerBook.Rows[0].BoughtText);
        Assert.Equal("3 khách", vm.CustomerBook.CountText);
    });

    [Fact]
    public Task ACustomerInNeitherPage_LeavesTheList_WhichIsReadAgainAtTheTop() => this.RunAsync(async vm =>
    {
        CustomerBookKey next = new(ChannelVmFixture.Contact, 1, "Lan");
        bool moved = false;
        this._book.Page = (_, after) => after is null
            ? new(OpStatus.Ok, [Lan], next, 2)
            : new(OpStatus.Ok, moved ? [] : [Minh], null);
        this.Show(vm);
        await vm.CustomerBook.LoadMoreCommand.ExecuteAsync(null).ConfigureAwait(true);
        await vm.CustomerBook.TopReachedCommand.ExecuteAsync(null).ConfigureAwait(true);
        this._book.Requests.Clear();
        moved = true;

        this._care.PushDeal(Won(s_minh));

        Assert.Equal(["Lan"], Names(vm));
        Assert.Equal("2 khách", vm.CustomerBook.CountText);
        Assert.Equal(2, this._book.Requests.Count);

        await vm.CustomerBook.TopReachedCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.Equal(3, this._book.Requests.Count);
        await vm.CustomerBook.TopReachedCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.Equal(3, this._book.Requests.Count);
    });

    [Theory]
    [InlineData("84 900 000 567")]
    [InlineData("84900000567")]
    [InlineData("+84 900.000.567")]
    public Task TheHolderOfANumberTypedWith84_IsLookedUpWith0(string typed) => this.RunAsync(async vm =>
    {
        this.Show(vm);
        this._book.AddAnswer = new(OpStatus.Conflict, ChannelVmFixture.Contact);
        vm.CustomerBook.OpenAddCommand.Execute(null);
        vm.CustomerBook.Add.Name = "Mai";
        vm.CustomerBook.Add.Phone = typed;
        await vm.CustomerBook.Add.SaveCommand.ExecuteAsync(null).ConfigureAwait(true);
        this._book.Requests.Clear();

        await vm.CustomerBook.Add.OpenHolderCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal("0900000567", this._book.Requests[0].Request.Text);
    });

    [Fact]
    public Task ARangeThatRunsBackwards_IsSaidAndNotAsked() => this.RunAsync(vm =>
    {
        this.Show(vm);
        Choose(vm.CustomerBook.Dates.Choices, "Chọn ngày");
        vm.CustomerBook.Dates.FromDate = new DateTime(2026, 12, 10);
        this._book.Requests.Clear();

        vm.CustomerBook.Dates.ToDate = new DateTime(2026, 12, 5);

        Assert.Empty(this._book.Requests);
        Assert.Equal("Ngày cuối trước ngày đầu", vm.CustomerBook.RangeNotice);

        // Another choice asks with the last range that could be asked.
        vm.CustomerBook.PhoneChoices[1].SelectCommand.Execute(null);
        Assert.Equal(0, this.Asked.AddedToUnixMs);
        Assert.NotEqual(0, this.Asked.AddedFromUnixMs);

        vm.CustomerBook.Dates.ToDate = new DateTime(2026, 12, 15);

        Assert.False(vm.CustomerBook.HasRangeNotice);
        Assert.NotEqual(0, this.Asked.AddedToUnixMs);
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData("123", "mai@example.com", "Số điện thoại chưa đúng", "")]
    [InlineData("0900000321x", "", "Số điện thoại chưa đúng", "")]
    [InlineData("+0900000321", "", "Số điện thoại chưa đúng", "")]
    [InlineData("0900000321", "mai", "", "Email chưa đúng")]
    [InlineData("", "a@b@c", "", "Email chưa đúng")]
    public Task ARefusedValue_IsSaidAtItsField_AndNotSent(string phone, string email, string phoneError, string emailError) => this.RunAsync(async vm =>
    {
        this.Show(vm);
        vm.CustomerBook.OpenAddCommand.Execute(null);
        vm.CustomerBook.Add.Name = "Mai";
        (vm.CustomerBook.Add.Phone, vm.CustomerBook.Add.Details.Email) = (phone, email);

        await vm.CustomerBook.Add.SaveCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Empty(this._book.Added);
        Assert.Equal((phoneError, emailError), (vm.CustomerBook.Add.PhoneError, vm.CustomerBook.Add.Details.EmailError));
        Assert.False(vm.CustomerBook.Add.HasMessage);
    });

    [Theory]
    [InlineData("84900000321")]
    [InlineData("(090) 000-03.21")]
    [InlineData("+1 202 555 0100")]
    public Task APhoneTheServerTakes_IsSent(string phone) => this.RunAsync(async vm =>
    {
        this.Show(vm);
        vm.CustomerBook.OpenAddCommand.Execute(null);
        vm.CustomerBook.Add.Name = "Mai";
        vm.CustomerBook.Add.Phone = phone;

        await vm.CustomerBook.Add.SaveCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(phone, Assert.Single(this._book.Added).Phone);
    });

    [Fact]
    public Task ARefusedEmailInTheRecord_IsSaidAtItsField_AndNotSaved() => this.RunAsync(async vm =>
    {
        this.Show(vm);
        vm.CustomerBook.OpenCommand.Execute(vm.CustomerBook.Rows[0]);
        vm.RecordDetails.EditCommand.Execute(null);
        vm.RecordDetails.Form.Email = "lan";

        await vm.RecordDetails.SaveCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Empty(this._book.Saved);
        Assert.Equal("Email chưa đúng", vm.RecordDetails.Form.EmailError);
        Assert.True(vm.RecordDetails.IsEditing);
    });

    private static CustomerDeal Won(Guid contact)
        => new(Guid.CreateVersion7(), contact, FakeCustomerCareClient.New, string.Empty, null, DealOutcome.Won, DealLostReason.None, s_now, 2);

    [Fact]
    public Task AConversationThatMovedToAnotherCustomer_TakesTheOldRowAway() => this.RunAsync(vm =>
    {
        this.Show(vm);
        this._book.Page = (_, _) => new(OpStatus.Unavailable, [], null);

        this._session.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(Pushed(s_now) with { ChannelContactId = s_minh });

        Assert.Equal(["Minh"], Names(vm));
        return Task.CompletedTask;
    });

    [Fact]
    public Task TheListedChannelTags_FollowThePush() => this.RunAsync(vm =>
    {
        this.Show(vm);

        IReadOnlyList<ConversationLabelItem> renamed = [new ConversationLabelItem { LabelId = s_vip, Name = "Khách quen" }];
        this._session.OmnichannelTagsChanged += Raise.Event<Action<IReadOnlyList<ConversationLabelItem>>>(renamed);

        Assert.Equal("Khách quen", vm.CustomerBook.Rows[0].TagsText);
        Assert.Contains(vm.CustomerBook.TagChoices, c => c.Text == "Khách quen");
        return Task.CompletedTask;
    });

    [Fact]
    public Task TheConnection_GoesAndComesBack() => this.RunAsync(vm =>
    {
        this.Show(vm);
        ISessionConnectionWorkspaceSession connection = (ISessionConnectionWorkspaceSession)this._session;

        connection.ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Reconnecting);

        Assert.True(vm.CustomerBook.IsOffline);
        Assert.Equal(2, vm.CustomerBook.Rows.Count);
        this._book.Customers[0] = Lan with { Name = "Lan Phạm" };

        connection.ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Connected);

        Assert.False(vm.CustomerBook.IsOffline);
        Assert.Equal("Lan Phạm", vm.CustomerBook.Rows[0].Name);
        return Task.CompletedTask;
    });

    [Fact]
    public Task TheLock_EmptiesTheBook_AndALateAnswerStaysOut() => this.RunAsync(async vm =>
    {
        TaskCompletionSource hold = new();
        this.Show(vm);
        vm.CustomerBook.SearchText = "La";
        vm.CustomerBook.PhoneChoices[1].SelectCommand.Execute(null);
        this._book.HoldPage = hold;
        Task retry = vm.CustomerBook.RetryCommand.ExecuteAsync(null);

        vm.SetCustomerBookLocked(true);
        hold.SetResult();
        await retry.ConfigureAwait(true);

        Assert.Empty(vm.CustomerBook.Rows);
        Assert.Equal(string.Empty, vm.CustomerBook.SearchText);
        Assert.False(vm.CustomerBook.HasChoices);
        Assert.Equal(string.Empty, vm.CustomerBook.CountText);
        Assert.Equal(0, this._book.ContactListeners);

        vm.SetCustomerBookLocked(false);

        Assert.Equal(["Lan", "Minh"], Names(vm));
    });

    [Fact]
    public Task LosingTheRight_EmptiesTheBook() => this.RunAsync(async vm =>
    {
        this.Show(vm);
        vm.CustomerBook.SearchText = "La";

        this.Grant();

        Assert.Empty(vm.CustomerBook.Rows);
        Assert.Equal(string.Empty, vm.CustomerBook.SearchText);
        Assert.Equal(0, this._book.ContactListeners);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task CustomersWithheld_EmptyTheBook() => this.RunAsync(vm =>
    {
        this.Show(vm);
        this._book.Customers.Clear();

        ((ICustomerAccessWorkspaceSession)this._session).CustomerAccessChanged += Raise.Event<Action<bool>>(true);

        Assert.Empty(vm.CustomerBook.Rows);
        return Task.CompletedTask;
    });

    [Fact]
    public Task AConversationThatIsGone_TakesItsCustomer() => this.RunAsync(vm =>
    {
        this.Show(vm);

        this._session.OmnichannelConversationGone += Raise.Event<Action<Guid>>(ChannelVmFixture.Room);

        Assert.Equal(["Minh"], Names(vm));
        return Task.CompletedTask;
    });

    [Fact]
    public Task OpeningARow_OpensTheRecord_AndMarksIt() => this.RunAsync(vm =>
    {
        this.Show(vm);

        vm.CustomerBook.OpenCommand.Execute(vm.CustomerBook.Rows[1]);

        Assert.True(vm.Customers.Record.IsOpen);
        Assert.Equal(s_minh, vm.Customers.Record.ContactId);
        Assert.False(vm.Customers.Record.HasConversation);
        Assert.Equal([false, true], vm.CustomerBook.Rows.Select(r => r.IsRecordOpen));
        return Task.CompletedTask;
    });

    [Fact]
    public Task AnAddedCustomer_IsReadAndItsRecordOpens() => this.RunAsync(async vm =>
    {
        this.Show(vm);
        CustomerAddViewModel add = vm.CustomerBook.Add;
        vm.CustomerBook.OpenAddCommand.Execute(null);
        Assert.False(add.SaveCommand.CanExecute(null));
        add.Name = " Cô Mai ";
        add.Phone = "0900000321";
        add.ShowMoreCommand.Execute(null);
        add.Details.Day = 29;
        add.Details.Month = 2;
        add.Details.Email = " mai@example.com ";
        add.Details.Genders[1].ChooseCommand.Execute(null);
        this._book.Contact = new(OpStatus.Ok, "Cô Mai", "0900000321");
        this._book.Requests.Clear();

        await add.SaveCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(new NewCustomer("Cô Mai", "0900000321", 29, 2, 0, "mai@example.com", MemberGender.Female), Assert.Single(this._book.Added));
        Assert.False(add.IsOpen);
        Assert.Equal(this._book.AddAnswer.ContactId, vm.Customers.Record.ContactId);
        Assert.Equal("Cô Mai", vm.Customers.Record.Name);
        _ = Assert.Single(this._book.Requests);
    });

    [Theory]
    [InlineData(31, 4, null)]
    [InlineData(29, 2, 2025)]
    [InlineData(3, null, null)]
    public Task ABirthdayThatDoesNotExist_IsNotSent(int day, int? month, int? year) => this.RunAsync(async vm =>
    {
        this.Show(vm);
        vm.CustomerBook.OpenAddCommand.Execute(null);
        vm.CustomerBook.Add.Name = "Mai";
        (vm.CustomerBook.Add.Details.Day, vm.CustomerBook.Add.Details.Month, vm.CustomerBook.Add.Details.Year) = (day, month, year);

        await vm.CustomerBook.Add.SaveCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Empty(this._book.Added);
        Assert.Equal("Ngày sinh chưa đúng", vm.CustomerBook.Add.Details.BirthdayError);

        vm.CustomerBook.Add.Details.Day = null;

        Assert.False(vm.CustomerBook.Add.Details.HasBirthdayError);
    });

    [Fact]
    public Task ANumberInUse_LeadsToTheCustomerWhoHasIt() => this.RunAsync(async vm =>
    {
        this.Show(vm);
        this._book.AddAnswer = new(OpStatus.Conflict, ChannelVmFixture.Contact);
        vm.CustomerBook.OpenAddCommand.Execute(null);
        vm.CustomerBook.Add.Name = "Mai";
        vm.CustomerBook.Add.Phone = "0900000567";

        await vm.CustomerBook.Add.SaveCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.True(vm.CustomerBook.Add.IsOpen);
        Assert.Equal("Số này đã có khách khác", vm.CustomerBook.Add.Message);
        Assert.True(vm.CustomerBook.Add.CanOpenHolder);
        this._book.Requests.Clear();

        await vm.CustomerBook.Add.OpenHolderCommand.ExecuteAsync(null).ConfigureAwait(true);

        // The holder is looked up by the number, for the name and the conversation of the record.
        Assert.Equal("0900000567", this._book.Requests[0].Request.Text);
        Assert.False(vm.CustomerBook.Add.IsOpen);
        Assert.Equal((ChannelVmFixture.Contact, "Lan", true), (vm.Customers.Record.ContactId, vm.Customers.Record.Name, vm.Customers.Record.HasConversation));
    });

    [Fact]
    public Task ANumberOfSomebodyTheMemberMayNotSee_HasNoLink() => this.RunAsync(async vm =>
    {
        this.Show(vm);
        this._book.AddAnswer = new(OpStatus.Conflict, Guid.Empty);
        vm.CustomerBook.OpenAddCommand.Execute(null);
        vm.CustomerBook.Add.Name = "Mai";

        await vm.CustomerBook.Add.SaveCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.True(vm.CustomerBook.Add.HasMessage);
        Assert.False(vm.CustomerBook.Add.CanOpenHolder);
    });

    [Theory]
    [InlineData(OpStatus.Invalid, "Kiểm tra lại thông tin")]
    [InlineData(OpStatus.Unavailable, "Chưa thêm được")]
    public Task AnAddThatDidNotWork_KeepsWhatWasTyped(OpStatus status, string message) => this.RunAsync(async vm =>
    {
        this.Show(vm);
        this._book.AddAnswer = new(status, Guid.Empty);
        vm.CustomerBook.OpenAddCommand.Execute(null);
        vm.CustomerBook.Add.Name = "Mai";

        await vm.CustomerBook.Add.SaveCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal((true, "Mai", message), (vm.CustomerBook.Add.IsOpen, vm.CustomerBook.Add.Name, vm.CustomerBook.Add.Message));
        _ = Assert.Single(this._book.Added);
    });

    [Fact]
    public Task AnAddAnsweredAfterTheFormWasLeft_OnlyShowsInTheList() => this.RunAsync(async vm =>
    {
        this.Show(vm);
        TaskCompletionSource hold = new();
        this._book.HoldAdd = hold;
        vm.CustomerBook.OpenAddCommand.Execute(null);
        vm.CustomerBook.Add.Name = "Mai";
        Task save = vm.CustomerBook.Add.SaveCommand.ExecuteAsync(null);
        vm.CustomerBook.Add.CloseCommand.Execute(null);
        vm.CustomerBook.OpenAddCommand.Execute(null);
        this._book.Requests.Clear();

        hold.SetResult();
        await save.ConfigureAwait(true);

        Assert.True(vm.CustomerBook.Add.IsOpen);
        Assert.False(vm.CustomerBook.Add.IsSaving);
        Assert.False(vm.Customers.Record.IsOpen);
        _ = Assert.Single(this._book.Requests);
    });

    [Fact]
    public Task TheRecord_ShowsTheThreeDetails_AndThePhoneOfACustomerWithoutAConversation() => this.RunAsync(vm =>
    {
        this.Show(vm);

        vm.CustomerBook.OpenCommand.Execute(vm.CustomerBook.Rows[0]);

        CustomerDetailsViewModel details = vm.RecordDetails;
        Assert.True(details.IsVisible);
        Assert.Equal(("05/03/1990", "lan@example.com", "Nữ"), (details.BirthdayText, details.EmailText, details.GenderText));
        Assert.True(details.CanEdit);
        // With a conversation the card above has name and phone.
        Assert.False(details.HasPhone);
        Assert.Empty(this._book.ContactsRead);

        this._book.Details = new(OpStatus.Ok, new CustomerDetails(1, 5, 3, 0, string.Empty, MemberGender.Unspecified));
        vm.CustomerBook.OpenCommand.Execute(vm.CustomerBook.Rows[1]);

        Assert.Equal(("05/03", "Chưa có", "Chưa có"), (details.BirthdayText, details.EmailText, details.GenderText));
        Assert.Equal("0900000123", details.Phone);
        Assert.Equal("Lan Nguyễn", vm.Customers.Record.Name);

        vm.Customers.Record.CloseCommand.Execute(null);

        Assert.False(details.IsVisible);
        Assert.Equal(string.Empty, details.Phone);
        Assert.Equal(0, this._book.ContactListeners - 1);
        return Task.CompletedTask;
    });

    [Fact]
    public Task DetailsReadForAnotherRecord_NeverLand() => this.RunAsync(async vm =>
    {
        this.Show(vm);
        TaskCompletionSource hold = new();
        this._book.HoldDetails = hold;
        vm.CustomerBook.OpenCommand.Execute(vm.CustomerBook.Rows[0]);
        this._book.Details = new(OpStatus.Ok, new CustomerDetails(1, 0, 0, 0, "minh@example.com", MemberGender.Male));
        vm.CustomerBook.OpenCommand.Execute(vm.CustomerBook.Rows[1]);

        hold.SetResult();
        await Task.Yield();

        Assert.Equal("minh@example.com", vm.RecordDetails.EmailText);
    });

    [Fact]
    public Task EditedDetails_AreSavedAtTheVersionRead() => this.RunAsync(async vm =>
    {
        this.Show(vm);
        vm.CustomerBook.OpenCommand.Execute(vm.CustomerBook.Rows[0]);
        CustomerDetailsViewModel details = vm.RecordDetails;
        details.EditCommand.Execute(null);
        Assert.True(details.IsEditing);
        Assert.Equal((5, 3, 1990, "lan@example.com"), (details.Form.Day, details.Form.Month, details.Form.Year, details.Form.Email));
        details.Form.Email = " moi@example.com ";

        await details.SaveCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(
            (ChannelVmFixture.Contact, new CustomerDetails(4, 5, 3, 1990, "moi@example.com", MemberGender.Female)),
            Assert.Single(this._book.Saved));
        Assert.False(details.IsEditing);
        Assert.Equal("moi@example.com", details.EmailText);
        Assert.False(details.HasMessage);

        // The next write names the version the last one answered.
        details.EditCommand.Execute(null);
        await details.SaveCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.Equal(5, this._book.Saved[^1].Details.Version);
    });

    [Fact]
    public Task AStaleWrite_SaysSo_AndShowsTheNewValues() => this.RunAsync(async vm =>
    {
        this.Show(vm);
        vm.CustomerBook.OpenCommand.Execute(vm.CustomerBook.Rows[0]);
        this._book.SaveAnswer = new(OpStatus.Stale, new CustomerDetails(9, 0, 0, 0, "khac@example.com", MemberGender.Other));
        vm.RecordDetails.EditCommand.Execute(null);

        await vm.RecordDetails.SaveCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.False(vm.RecordDetails.IsEditing);
        Assert.Equal("Đã có người sửa trước", vm.RecordDetails.Message);
        Assert.Equal("khac@example.com", vm.RecordDetails.EmailText);
    });

    [Fact]
    public Task AFailedWrite_KeepsTheForm() => this.RunAsync(async vm =>
    {
        this.Show(vm);
        vm.CustomerBook.OpenCommand.Execute(vm.CustomerBook.Rows[0]);
        this._book.SaveAnswer = new(OpStatus.Unavailable, null);
        vm.RecordDetails.EditCommand.Execute(null);
        vm.RecordDetails.Form.Email = "moi@example.com";

        await vm.RecordDetails.SaveCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.True(vm.RecordDetails.IsEditing);
        Assert.Equal("moi@example.com", vm.RecordDetails.Form.Email);
        Assert.Equal("Chưa lưu được", vm.RecordDetails.Message);
    });

    [Fact]
    public Task AWriteAnsweredAfterAnotherRecordOpened_ChangesNothingThere() => this.RunAsync(async vm =>
    {
        this.Show(vm);
        vm.CustomerBook.OpenCommand.Execute(vm.CustomerBook.Rows[0]);
        TaskCompletionSource hold = new();
        this._book.HoldSave = hold;
        this._book.SaveAnswer = new(OpStatus.Unavailable, null);
        vm.RecordDetails.EditCommand.Execute(null);
        Task save = vm.RecordDetails.SaveCommand.ExecuteAsync(null);
        vm.CustomerBook.OpenCommand.Execute(vm.CustomerBook.Rows[1]);

        hold.SetResult();
        await save.ConfigureAwait(true);

        Assert.False(vm.RecordDetails.HasMessage);
        Assert.False(vm.RecordDetails.IsSaving);
    });

    [Fact]
    public Task TheRecord_FollowsAContactPush_TheLock_AndTheRight() => this.RunAsync(async vm =>
    {
        this.Show(vm);
        vm.CustomerBook.OpenCommand.Execute(vm.CustomerBook.Rows[1]);

        this._book.PushContact(s_minh, "Minh Trần", "0900000888");
        Assert.Equal(("0900000888", "Minh Trần"), (vm.RecordDetails.Phone, vm.Customers.Record.Name));

        vm.RecordDetails.EditCommand.Execute(null);
        this.Grant(OmnichannelPermissions.Read);
        Assert.False(vm.RecordDetails.IsEditing);
        Assert.False(vm.RecordDetails.CanEdit);

        vm.SetCustomerBookLocked(true);
        Assert.False(vm.RecordDetails.IsVisible);
        Assert.Equal(string.Empty, vm.RecordDetails.Phone);

        this._book.DetailsRead.Clear();
        vm.SetCustomerBookLocked(false);
        Assert.Equal([s_minh], this._book.DetailsRead);

        ISessionConnectionWorkspaceSession connection = (ISessionConnectionWorkspaceSession)this._session;
        connection.ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Reconnecting);
        connection.ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Connected);
        Assert.Equal([s_minh, s_minh], this._book.DetailsRead);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    private static ConversationRoomItem Pushed(DateTimeOffset at) => new()
    {
        RoomId = ChannelVmFixture.Room,
        Section = WorkspaceSection.Omnichannel,
        Kind = ConversationKind.ExternalCustomer,
        ExternalChannel = ChannelKind.ZaloPersonal,
        Title = "Lan",
        ChannelContactId = ChannelVmFixture.Contact,
        LastSeq = 2,
        LastActivityAtUtc = at,
    };

    private static DateTimeOffset Midnight(TimeProvider time, int days)
    {
        DateTime day = TimeZoneInfo.ConvertTime(time.GetUtcNow(), time.LocalTimeZone).Date.AddDays(days);
        return new DateTimeOffset(day, time.LocalTimeZone.GetUtcOffset(day));
    }

    private static void Choose(IEnumerable<FilterChoiceViewModel> choices, string text)
        => choices.Single(c => c.Text == text).SelectCommand.Execute(null);

    private static string[] Names(WorkspaceViewModel vm) => [.. vm.CustomerBook.Rows.Select(static r => r.Name)];

    private static async Task UntilAsync(Func<bool> done)
    {
        for (int i = 0; i < 500 && !done(); i++)
        {
            await Task.Delay(10).ConfigureAwait(true);
        }

        Assert.True(done());
    }

    // The time of a message of today as the device writes it.
    private string Local(string shown, DateTimeOffset at)
        => shown == TimeZoneInfo.ConvertTime(at, this._time.LocalTimeZone).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture) ? "10:00" : shown;

    private void Show(WorkspaceViewModel vm)
    {
        vm.Customers.ShowBookCommand.Execute(null);
        vm.SwitchSectionCommand.Execute(WorkspaceSection.Crm);
    }

    private void Grant(params string[] permissions)
    {
        OmnichannelPermissionSet set = OmnichannelPermissionSet.Create(permissions);
        _ = this._session.OmnichannelPermissions.Returns(set);
        this._session.OmnichannelPermissionsChanged += Raise.Event<Action<OmnichannelPermissionSet>>(set);
    }

    private async Task RunAsync(Func<WorkspaceViewModel, Task> test, string[]? permissions = null)
    {
        this._book.Customers.Add(Lan);
        this._book.Customers.Add(Minh);
        this._session = ChannelVmFixture.CreateSession(
            OmnichannelPermissionSet.Create(permissions ?? [OmnichannelPermissions.Read, OmnichannelPermissions.Handle]), withConnection: true, withAccess: true);
        _ = this._session.CustomerBook.Returns(this._book);
        _ = this._session.CustomerCareClient.Returns(this._care);
        _ = this._session.LoadOmnichannelTagsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>(
            [new ConversationLabelItem { LabelId = s_vip, Name = "VIP" }]));
        this._care.Names[s_colleague] = "Anh Tuấn";
        DirectoryStub.Answers(this._session, [new ConversationMemberItem { MemberId = s_colleague, DisplayName = "Anh Tuấn" }], ChannelSessionFixture.Me);
        WorkspaceViewModel vm = new(this._session, new FakeSynchronousUIDispatcher(), this._loc, new FakeFilePickerService(), this._time);
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            this._care.Requests.Clear();
            await test(vm).ConfigureAwait(true);
        }
    }
}
