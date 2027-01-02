// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Socket.Omnichannel.Customers;
using Nx.Web.Pages.Crm;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Screens.Crm;
using Xunit;
using static Nx.Web.Tests.Crm.FakeDealStages;

namespace Nx.Web.Tests.Crm;

/// <summary>The customers in care: the board, the list and their filters.</summary>
[SuppressMessage("Usage", "BL0006", Justification = "DomRenderer is a renderer; disposing it names that type.")]
[SuppressMessage("Reliability", "CA2000", Justification = "The harness disposes every page it shows.")]
public sealed class CustomersPageTests : CrmHarness
{
    [Fact]
    public async Task Board_HasAColumnForEachStepInUse_WithItsCardsAndNoAmount()
    {
        DomRenderer page = await this.ShowAsync<Customers>(Lead).ConfigureAwait(true);

        IReadOnlyList<DomNode> nodes = await page.NodesAsync().ConfigureAwait(true);

        DomNode[] columns = [.. nodes.Where(static n => n.HasClass("board__col") && !n.HasClass("board__col--closed"))];
        Assert.Equal(["Won", "Lost"], nodes.Where(static n => n.HasClass("board__col")).Skip(columns.Length).Select(static n => n.Attribute("data-outcome")));
        Assert.Equal([New.StageId.ToString(), Advise.StageId.ToString(), Quote.StageId.ToString()], columns.Select(static c => c.Attribute("data-stage")));
        Assert.Equal(["1", "1", "0"], columns.Select(static c => c.All().Single(n => n.HasClass("board__count")).Text.Trim()));
        DomNode card = Assert.Single(columns[0].All(), static n => n.HasClass("crm-card"));
        DomNode link = Assert.Single(card.All(), static n => n.HasClass("crm-card__name"));
        Assert.Equal("Khách An", link.Text.Trim());
        Assert.Equal($"customers/{this.Data.An.ContactId}", link.Attribute("href"));
        Assert.Equal("false", link.Attribute("draggable"));
        Assert.Contains("Crm_LateSince", card.Text, StringComparison.Ordinal);
        Assert.Contains("Crm_Kind_Call", card.Text, StringComparison.Ordinal);
        Assert.Contains("Đồng Nghiệp", card.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("₫", string.Concat(columns.Select(static c => c.Text)), StringComparison.Ordinal);
    }

    // The next task is what a card says first: since when it is late, or how many days.
    [Fact]
    public async Task ACard_SaysSinceWhenTheTaskIsLate()
    {
        CultureInfo previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi-VN");
        try
        {
            this.Translated = true;
            DomRenderer page = await this.ShowAsync<Customers>(Lead, arrange: static data => data.AddCustomer("Khách Dũng", New, -3 * 24 * 60 * 60_000L))
                .ConfigureAwait(true);

            IReadOnlyList<DomNode> nodes = await page.NodesAsync().ConfigureAwait(true);

            Assert.Contains(nodes, static n => n.HasClass("crm-card__line") && n.Text.Trim() == "Gọi · quá hạn từ 11:00");
            Assert.Contains(nodes, static n => n.HasClass("crm-card__line") && n.Text.Trim() == "Gọi · quá hạn 3 ngày");
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public async Task ASumOfAStep_IsOnlyInTheStepFilter()
    {
        DomRenderer page = await this.ShowAsync<Customers>(Reader).ConfigureAwait(true);

        IReadOnlyList<DomNode> nodes = await page.NodesAsync().ConfigureAwait(true);

        DomNode select = nodes.Single(static n => n.Attribute("id") == "crm-step");
        Assert.Contains(select.All(), static n => n.Tag == "option" && n.Text.Trim() == "Mới · 4 · 1.500.000\u00A0₫");
        Assert.DoesNotContain("₫", nodes.Single(static n => n.Attribute("id") == "crm-board").Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACustomerWithATaskOnly_IsCountedUnderTheBoard_AndOpensTheList()
    {
        DomRenderer page = await this.ShowAsync<Customers>(Reader).ConfigureAwait(true);
        Assert.DoesNotContain(await page.NodesAsync().ConfigureAwait(true), static n => n.HasClass("crm-card__name") && n.Text.Trim() == "Khách Chi");

        await page.ClickAsync(await page.ByIdAsync("crm-without-step").ConfigureAwait(true)).ConfigureAwait(true);

        DomNode list = await page.ByIdAsync("crm-list").ConfigureAwait(true);
        Assert.Contains("Khách Chi", list.Text, StringComparison.Ordinal);
        Assert.Contains("Khách An", list.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ComingBackFromACustomerOfTheList_ShowsTheListAgain()
    {
        DomRenderer page = await this.OpenTheListAsync().ConfigureAwait(true);
        DomNode list = await page.ByIdAsync("crm-list").ConfigureAwait(true);
        await page.ClickAsync(list.All().First(static n => n.Tag == "a")).ConfigureAwait(true);

        DomRenderer back = await this.RenderAsync<Customers>().ConfigureAwait(true);

        _ = await back.ByIdAsync("crm-list").ConfigureAwait(true);
        await back.ClickAsync(await back.ByIdAsync("crm-list-back").ConfigureAwait(true)).ConfigureAwait(true);
        _ = await back.ByIdAsync("crm-board").ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnyOtherVisit_OpensTheViewLastChosen(bool book)
    {
        DomRenderer page = await this.OpenTheListAsync().ConfigureAwait(true);
        if (book)
        {
            await page.ClickAsync(await page.ByIdAsync("crm-view-book").ConfigureAwait(true)).ConfigureAwait(true);
        }

        // The page is left before the menu leads back to it.
        await page.DisposeAsync().ConfigureAwait(true);
        this.Navigation.Go("customers");
        DomRenderer again = await this.RenderAsync<Customers>().ConfigureAwait(true);

        Assert.Equal("true", (await again.ByIdAsync(book ? "crm-view-book" : "crm-view-board").ConfigureAwait(true)).Attribute("aria-pressed"));
        Assert.Null(await again.FindAsync(static n => n.Attribute("id") == "crm-list").ConfigureAwait(true));
    }

    [Fact]
    public async Task LeavingTheRecordForAnotherPage_EndsTheWayBackToTheList()
    {
        DomRenderer page = await this.OpenTheListAsync().ConfigureAwait(true);
        DomNode list = await page.ByIdAsync("crm-list").ConfigureAwait(true);
        await page.ClickAsync(list.All().First(static n => n.Tag == "a")).ConfigureAwait(true);
        await page.DisposeAsync().ConfigureAwait(true);
        DomRenderer record = await this.RenderAsync<CustomerRecord>(new() { ["ContactId"] = this.Data.An.ContactId }).ConfigureAwait(true);

        this.Navigation.Go("tasks");
        await record.DisposeAsync().ConfigureAwait(true);
        this.Navigation.Go("customers");
        DomRenderer again = await this.RenderAsync<Customers>().ConfigureAwait(true);

        _ = await again.ByIdAsync("crm-board").ConfigureAwait(true);
    }

    private async Task<DomRenderer> OpenTheListAsync()
    {
        DomRenderer page = await this.ShowAsync<Customers>(Reader).ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("crm-without-step").ConfigureAwait(true)).ConfigureAwait(true);
        _ = await page.ByIdAsync("crm-list").ConfigureAwait(true);
        return page;
    }

    [Fact]
    public async Task TheFilters_ArePartOfTheAddress_AndAskTheServer()
    {
        DomRenderer page = await this.ShowAsync<Customers>(Reader).ConfigureAwait(true);

        await page.ClickAsync(await page.ByIdAsync("crm-filter-Overdue").ConfigureAwait(true)).ConfigureAwait(true);
        await page.RaiseAsync(await page.ByIdAsync("crm-step").ConfigureAwait(true), "onchange", new ChangeEventArgs { Value = Advise.StageId.ToString() }).ConfigureAwait(true);
        await page.RaiseAsync(await page.ByIdAsync("crm-mine").ConfigureAwait(true), "onchange", new ChangeEventArgs { Value = true }).ConfigureAwait(true);

        Assert.EndsWith($"customers?filter=overdue&step={Advise.StageId}&mine=1", this.Navigation.Uri, StringComparison.Ordinal);
        long endOfDay = new DateTimeOffset(2026, 3, 11, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds() - 1;
        _ = await this.Data.Customers.Received().ListCustomersAsync(
            new CustomerListQuery(endOfDay, CustomerListFilter.Overdue, Advise.StageId, true), null, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await this.Data.Customers.Received().GetCustomerTotalsAsync(true, endOfDay, Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal("true", (await page.ByIdAsync("crm-filter-Overdue").ConfigureAwait(true)).Attribute("aria-pressed"));
        Assert.All(this.Navigation.Visited, static v => Assert.DoesNotContain("Kh", v, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("today", CustomerListFilter.Today, "crm-filter-Today")]
    [InlineData("none", CustomerListFilter.WithoutFollowUp, "crm-filter-WithoutFollowUp")]
    public async Task AReload_ReadsTheFiltersFromTheAddress(string word, CustomerListFilter filter, string pressed)
    {
        DomRenderer page = await this.ShowAsync<Customers>(Reader, $"customers?filter={word}&step={New.StageId}&mine=1").ConfigureAwait(true);

        _ = await this.Data.Customers.Received().ListCustomersAsync(
            Arg.Is<CustomerListQuery>(q => q.Filter == filter && q.StageId == New.StageId && q.Mine), null, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal("true", (await page.ByIdAsync(pressed).ConfigureAwait(true)).Attribute("aria-pressed"));
        Assert.Equal(New.StageId.ToString(), (await page.ByIdAsync("crm-step").ConfigureAwait(true)).Attribute("value"));
        Assert.Equal([New.StageId.ToString()], (await page.NodesAsync().ConfigureAwait(true)).Where(static n => n.HasClass("board__col") && n.Has("data-stage")).Select(static n => n.Attribute("data-stage")));
    }

    [Fact]
    public async Task TheStepSwitcher_ChoosesTheColumnThatANarrowScreenShows()
    {
        DomRenderer page = await this.ShowAsync<Customers>(Reader).ConfigureAwait(true);
        Assert.Equal([New.StageId.ToString()], await ShownAsync(page).ConfigureAwait(true));

        DomNode advise = (await page.NodesAsync().ConfigureAwait(true)).Single(static n => n.HasClass("board-steps"))
            .All().Single(static n => n.Tag == "button" && n.Text.Contains("Tư vấn", StringComparison.Ordinal));
        await page.ClickAsync(advise).ConfigureAwait(true);

        Assert.Equal([Advise.StageId.ToString()], await ShownAsync(page).ConfigureAwait(true));
    }

    [Fact]
    public async Task ABoardWhoseFirstStepHoldsNobody_OpensTheFirstThatHoldsSomeone()
    {
        DomRenderer page = await this.ShowAsync<Customers>(Reader, arrange: data =>
        {
            data.Rows = [data.Binh];
            _ = data.Customers.GetCustomerTotalsAsync(default, default, default, default).ReturnsForAnyArgs(Task.FromResult(new CustomerTotalsOutcome(
                OpStatus.Ok, 1, 0, 0, 0, [new CustomerStageTotalSnapshot(Advise.StageId, 1, 0)], 0, 0, 0)));
        }).ConfigureAwait(true);

        Assert.Equal([Advise.StageId.ToString()], await ShownAsync(page).ConfigureAwait(true));
    }

    [Fact]
    public async Task Move_ByTheMenu_SendsTheVersion_AndKeepsTheFocusOnTheCard()
    {
        DomRenderer page = await this.ShowAsync<Customers>(Handler).ConfigureAwait(true);
        DomNode entry = (await ColumnAsync(page, New).ConfigureAwait(true)).All()
            .Single(n => n.HasClass("act-move") && n.Attribute("data-stage") == Quote.StageId.ToString());

        await page.ClickAsync(entry).ConfigureAwait(true);

        _ = await this.Data.Deals.Received(1).MoveDealStageAsync(this.Data.An.Deal!.DealId, 1, Quote.StageId, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        DomNode moved = (await ColumnAsync(page, Quote).ConfigureAwait(true)).All().Single(static n => n.HasClass("crm-card__name"));
        Assert.Equal("Khách An", moved.Text.Trim());
        Assert.Equal(moved.ReferenceId, Assert.Single(this.Js.Focused));
    }

    [Fact]
    public async Task Move_ByDragging_ShowsAtOnce_AndADropOnItsOwnColumnSendsNothing()
    {
        DomRenderer page = await this.ShowAsync<Customers>(Handler).ConfigureAwait(true);
        TaskCompletionSource<DealWriteOutcome> pending = new();
        _ = this.Data.Deals.MoveDealStageAsync(default, default, default, default).ReturnsForAnyArgs(pending.Task);

        await DragAsync(page, "Khách An").ConfigureAwait(true);
        await DropAsync(page, New).ConfigureAwait(true);
        _ = await this.Data.Deals.DidNotReceiveWithAnyArgs().MoveDealStageAsync(default, default, default, default).ConfigureAwait(true);

        await DragAsync(page, "Khách An").ConfigureAwait(true);
        Task drop = DropAsync(page, Advise);

        Assert.Contains("Khách An", (await ColumnAsync(page, Advise).ConfigureAwait(true)).Text, StringComparison.Ordinal);
        pending.SetResult(new DealWriteOutcome(OpStatus.Ok, this.Data.An.Deal! with { StageId = Advise.StageId, Version = 2 }));
        await drop.ConfigureAwait(true);
        _ = await this.Data.Deals.Received(1).MoveDealStageAsync(this.Data.An.Deal!.DealId, 1, Advise.StageId, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(OpStatus.Stale, "Crm_Error_Stale")]
    [InlineData(OpStatus.Conflict, "Crm_Error_Stale")]
    [InlineData(OpStatus.Forbidden, "Error_Forbidden")]
    public async Task ARefusedMove_PutsTheCardBack_AndSaysWhy(OpStatus status, string key)
    {
        DomRenderer page = await this.ShowAsync<Customers>(Handler).ConfigureAwait(true);
        _ = this.Data.Deals.MoveDealStageAsync(default, default, default, default).ReturnsForAnyArgs(Task.FromResult(new DealWriteOutcome(status, null)));

        await DragAsync(page, "Khách An").ConfigureAwait(true);
        await DropAsync(page, Quote).ConfigureAwait(true);

        Assert.Contains("Khách An", (await ColumnAsync(page, New).ConfigureAwait(true)).Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Khách An", (await ColumnAsync(page, Quote).ConfigureAwait(true)).Text, StringComparison.Ordinal);
        Assert.Equal(key, (await page.ByIdAsync("crm-error").ConfigureAwait(true)).Text.Trim());
    }

    [Fact]
    public async Task WithoutTheHandleRight_NothingMoves()
    {
        DomRenderer page = await this.ShowAsync<Customers>(Reader).ConfigureAwait(true);

        IReadOnlyList<DomNode> nodes = await page.NodesAsync().ConfigureAwait(true);
        Assert.Equal(["false", "false"], nodes.Where(static n => n.HasClass("crm-card")).Select(static n => n.Attribute("draggable")));
        Assert.DoesNotContain(nodes, static n => n.HasClass("act-move") || n.HasClass("menu__item"));

        // A browser can still raise a drop: the screen refuses it.
        await DragAsync(page, "Khách An").ConfigureAwait(true);
        await DropAsync(page, Quote).ConfigureAwait(true);
        _ = await this.Data.Deals.DidNotReceiveWithAnyArgs().MoveDealStageAsync(default, default, default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task WithoutTheReadRight_NothingIsAsked()
    {
        _ = await this.ShowAsync<Customers>([Nx.Web.ViewModels.Session.AdminPermissions.QuickReplyManage]).ConfigureAwait(true);

        _ = await this.Data.Customers.DidNotReceiveWithAnyArgs().ListCustomersAsync(default!, default, default).ConfigureAwait(true);
        _ = await this.Data.Customers.DidNotReceiveWithAnyArgs().GetCustomerTotalsAsync(default, default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task APushedChange_IsShownAtOnce_ThenTheListIsReadAgain()
    {
        DomRenderer page = await this.ShowAsync<Customers>(Reader).ConfigureAwait(true);
        this.Data.Customers.ClearReceivedCalls();

        await page.Dispatcher.InvokeAsync(() => this.Data.PushDeal!(this.Data.An.Deal! with { StageId = Quote.StageId, Version = 3 })).ConfigureAwait(true);
        Assert.Contains("Khách An", (await ColumnAsync(page, Quote).ConfigureAwait(true)).Text, StringComparison.Ordinal);

        // An older version of the same deal does not move it back.
        await page.Dispatcher.InvokeAsync(() => this.Data.PushDeal!(this.Data.An.Deal! with { StageId = Advise.StageId, Version = 2 })).ConfigureAwait(true);
        Assert.Contains("Khách An", (await ColumnAsync(page, Quote).ConfigureAwait(true)).Text, StringComparison.Ordinal);

        await page.Dispatcher.InvokeAsync(() => this.Data.PushTask!(new FollowUpChange(this.Data.An.ContactId, this.Data.An.FollowUp! with { Kind = Nx.Contracts.Omnichannel.FollowUps.FollowUpKind.Meet }))).ConfigureAwait(true);
        Assert.Contains("Crm_Kind_Meet", (await ColumnAsync(page, Quote).ConfigureAwait(true)).Text, StringComparison.Ordinal);

        _ = await this.Data.Customers.DidNotReceiveWithAnyArgs().ListCustomersAsync(default!, default, default).ConfigureAwait(true);

        // A change of the steps is only a signal: the new name is read with the next gathered read.
        await page.Dispatcher.InvokeAsync(() => this.Data.Stages.Change(New, Advise, Quote with { Name = "Chờ cọc" })).ConfigureAwait(true);
        Assert.Contains("Chờ cọc", (await ColumnAsync(page, Quote).ConfigureAwait(true)).Text, StringComparison.Ordinal);
        _ = await this.Data.Customers.ReceivedWithAnyArgs(1).ListCustomersAsync(default!, default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task ADealClosedElsewhere_LeavesTheBoard()
    {
        DomRenderer page = await this.ShowAsync<Customers>(Reader).ConfigureAwait(true);

        await page.Dispatcher.InvokeAsync(() => this.Data.PushDeal!(this.Data.An.Deal! with { Outcome = DealOutcome.Won, Version = 2 })).ConfigureAwait(true);

        Assert.DoesNotContain("Khách An", (await page.ByIdAsync("crm-board").ConfigureAwait(true)).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task APushAboutACustomerNotShown_AddsNothing()
    {
        DomRenderer page = await this.ShowAsync<Customers>(Reader).ConfigureAwait(true);
        Guid stranger = Guid.CreateVersion7();

        await page.Dispatcher.InvokeAsync(() => this.Data.PushDeal!(this.Data.DealOf(stranger, Quote.StageId))).ConfigureAwait(true);
        await page.Dispatcher.InvokeAsync(() => this.Data.PushTask!(new FollowUpChange(stranger, this.Data.An.FollowUp! with { ContactId = stranger }))).ConfigureAwait(true);

        IReadOnlyList<DomNode> nodes = await page.NodesAsync().ConfigureAwait(true);
        Assert.Equal(2, nodes.Count(static n => n.HasClass("crm-card")));
        Assert.DoesNotContain((await ColumnAsync(page, Quote).ConfigureAwait(true)).All(), static n => n.HasClass("crm-card"));
    }

    [Fact]
    public async Task TheAnswerOfAnOlderWish_NeverLands()
    {
        DomRenderer page = await this.ShowAsync<Customers>(Reader).ConfigureAwait(true);
        TaskCompletionSource<CustomerListOutcome> slow = new();
        _ = this.Data.Customers.ListCustomersAsync(Arg.Is<CustomerListQuery>(q => q.Filter == CustomerListFilter.Overdue), default, default)
            .ReturnsForAnyArgs(call => call.ArgAt<CustomerListQuery>(0).Filter == CustomerListFilter.Overdue
                ? slow.Task
                : Task.FromResult(new CustomerListOutcome(OpStatus.Ok, [this.Data.Binh], null)));

        await page.Dispatcher.InvokeAsync(() => this.Navigation.Go("customers?filter=overdue")).ConfigureAwait(true);
        await page.Dispatcher.InvokeAsync(() => this.Navigation.Go("customers?filter=today")).ConfigureAwait(true);
        // Off the dispatcher and off xUnit's context, so the older read goes on to its end before the board is looked at.
        await Task.Run(() => slow.SetResult(new CustomerListOutcome(OpStatus.Ok, [this.Data.An], null))).ConfigureAwait(true);
        await page.Dispatcher.InvokeAsync(static () => { }).ConfigureAwait(true);

        DomNode board = await page.ByIdAsync("crm-board").ConfigureAwait(true);
        Assert.Contains("Khách Bình", board.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Khách An", board.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MoreCustomersThanOneRead_AreLoadedOnAsking_AndTheHeadsShowTheServersNumbers()
    {
        DomRenderer page = await this.ShowAsync<Customers>(Reader, arrange: data =>
        {
            int reads = 0;
            _ = data.Customers.ListCustomersAsync(default!, default, default).ReturnsForAnyArgs(_ =>
            {
                reads++;
                CustomerSnapshot row = reads == 1 ? data.An : data.Binh;
                return Task.FromResult(new CustomerListOutcome(OpStatus.Ok, reads is 1 or 11 ? [row] : [], reads < 11 ? new CustomerPageKey(row.ContactId, true, reads) : null));
            });
        }).ConfigureAwait(true);

        _ = await this.Data.Customers.ReceivedWithAnyArgs(CustomerListScreen.PagesRead).ListCustomersAsync(default!, default, default).ConfigureAwait(true);
        Assert.Equal("4", (await ColumnAsync(page, New).ConfigureAwait(true)).All().Single(static n => n.HasClass("board__count")).Text.Trim());

        await page.ClickAsync(await page.ByIdAsync("crm-more").ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Contains("Khách Bình", (await ColumnAsync(page, Advise).ConfigureAwait(true)).Text, StringComparison.Ordinal);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "crm-more").ConfigureAwait(true));
        Assert.Equal("1", (await ColumnAsync(page, New).ConfigureAwait(true)).All().Single(static n => n.HasClass("board__count")).Text.Trim());
    }

    [Fact]
    public async Task ARefusedList_CanBeRetried()
    {
        DomRenderer page = await this.ShowAsync<Customers>(Reader, arrange: static data => data.ListStatus = OpStatus.Unavailable).ConfigureAwait(true);
        Assert.Contains(await page.NodesAsync().ConfigureAwait(true), static n => n.Text.Contains("Error_Unavailable", StringComparison.Ordinal));
        this.Data.ListStatus = OpStatus.Ok;

        await page.ClickAsync((await page.FindAsync(static n => n.Tag == "button" && n.Text.Contains("State_Retry", StringComparison.Ordinal)).ConfigureAwait(true))!).ConfigureAwait(true);

        _ = await page.ByIdAsync("crm-board").ConfigureAwait(true);
    }

    [Fact]
    public async Task LosingTheReadRight_DropsEveryCustomer()
    {
        DomRenderer page = await this.ShowAsync<Customers>(Reader).ConfigureAwait(true);

        await page.Dispatcher.InvokeAsync(() => this.Data.PushPermissions!([])).ConfigureAwait(true);

        Assert.DoesNotContain(await page.NodesAsync().ConfigureAwait(true), static n => n.Text.Contains("Khách", StringComparison.Ordinal));
    }

    [Fact]
    public async Task LeavingThePage_EndsItsSubscriptions()
    {
        DomRenderer page = await this.ShowAsync<Customers>(Reader).ConfigureAwait(true);
        this.Data.DealSubscription.DidNotReceive().Dispose();

        await page.DisposeAsync().ConfigureAwait(true);

        this.Data.DealSubscription.Received(1).Dispose();
        this.Data.TaskSubscription.Received(1).Dispose();
        this.Data.Stages.Subscription.Received(1).Dispose();
    }

    [Fact]
    public async Task ACardWhoseDragWasCancelled_IsNotMovedByALaterDrop()
    {
        DomRenderer page = await this.ShowAsync<Customers>(Handler).ConfigureAwait(true);
        await DragAsync(page, "Khách An").ConfigureAwait(true);
        DomNode card = (await page.NodesAsync().ConfigureAwait(true))
            .Single(static n => n.HasClass("crm-card") && n.Text.Contains("Khách An", StringComparison.Ordinal));

        await page.RaiseAsync(card, "ondragend", new DragEventArgs()).ConfigureAwait(true);
        await DropAsync(page, Quote).ConfigureAwait(true);

        _ = await this.Data.Deals.DidNotReceiveWithAnyArgs().MoveDealStageAsync(default, default, default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task AChangeThatArrivesWhileMoreIsLoaded_IsReadAfterwards()
    {
        TaskCompletionSource<CustomerListOutcome> more = new();
        int reads = 0;
        DomRenderer page = await this.ShowAsync<Customers>(Reader, arrange: data =>
            _ = data.Customers.ListCustomersAsync(default!, default, default).ReturnsForAnyArgs(_ => ++reads == CustomerListScreen.PagesRead + 1
                ? more.Task
                : Task.FromResult(new CustomerListOutcome(OpStatus.Ok, [data.An], new CustomerPageKey(data.An.ContactId, true, reads))))).ConfigureAwait(true);
        // The click ends only with the answer, which is given below.
        Task click = page.ClickAsync(await page.ByIdAsync("crm-more").ConfigureAwait(true));

        await page.Dispatcher.InvokeAsync(() => this.Data.PushDeal!(this.Data.DealOf(Guid.CreateVersion7(), Quote.StageId))).ConfigureAwait(true);
        await Task.Run(() => more.SetResult(new CustomerListOutcome(OpStatus.Ok, [this.Data.Binh], null))).ConfigureAwait(true);
        await click.ConfigureAwait(true);
        await page.Dispatcher.InvokeAsync(() => this.Time.Advance(BurstTimer.Delay)).ConfigureAwait(true);
        await page.Dispatcher.InvokeAsync(static () => { }).ConfigureAwait(true);

        Assert.True(reads > CustomerListScreen.PagesRead + 1, "Read " + reads);
    }

    private static async Task<IEnumerable<string?>> ShownAsync(DomRenderer page)
        => [.. (await page.NodesAsync().ConfigureAwait(false)).Where(static n => n.HasClass("board__col--shown")).Select(static n => n.Attribute("data-stage"))];

    private static async Task<DomNode> ColumnAsync(DomRenderer page, DealStageSnapshot stage)
        => (await page.NodesAsync().ConfigureAwait(false)).Single(n => n.HasClass("board__col") && n.Attribute("data-stage") == stage.StageId.ToString());

    private static async Task DragAsync(DomRenderer page, string name)
    {
        DomNode card = (await page.NodesAsync().ConfigureAwait(false))
            .Single(n => n.HasClass("crm-card") && n.Text.Contains(name, StringComparison.Ordinal));
        await page.RaiseAsync(card, "ondragstart", new DragEventArgs()).ConfigureAwait(false);
    }

    private static async Task DropAsync(DomRenderer page, DealStageSnapshot stage)
        => await page.RaiseAsync(await ColumnAsync(page, stage).ConfigureAwait(false), "ondrop", new DragEventArgs()).ConfigureAwait(false);
}
