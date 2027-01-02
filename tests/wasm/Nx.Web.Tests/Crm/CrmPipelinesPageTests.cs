// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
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
using Nx.Web.ViewModels.Screens.Crm;
using Xunit;
using static Nx.Web.Tests.Crm.FakeDealStages;

namespace Nx.Web.Tests.Crm;

/// <summary>The customers, record and tasks pages of an organization with two pipelines.</summary>
[SuppressMessage("Usage", "BL0006", Justification = "DomRenderer is a renderer; disposing it names that type.")]
[SuppressMessage("Reliability", "CA2000", Justification = "The harness disposes every page it shows.")]
public sealed class CrmPipelinesPageTests : CrmHarness
{
    private DealPipelineSnapshot _support = default!;

    private DealStageSnapshot SupportNew => this._support.Stages[0];

    private void Two(CrmData data)
    {
        this._support = data.AddSupport();
        _ = data.AddCustomer("Khách Dung", this._support.Stages[0]);
    }

    [Fact]
    public async Task Board_ShowsTheStepsOfOnePipeline_AndTheOtherWhenChosen()
    {
        DomRenderer page = await this.ShowAsync<Customers>(Lead, arrange: this.Two).ConfigureAwait(true);

        Assert.Equal([New.StageId.ToString(), Advise.StageId.ToString(), Quote.StageId.ToString()], await StepsShownAsync(page).ConfigureAwait(true));
        DomNode chooser = await page.ByIdAsync("crm-pipeline").ConfigureAwait(true);
        Assert.Equal([PipelineId.ToString(), this._support.PipelineId.ToString()], Options(chooser));
        _ = await this.Data.Customers.Received().ListCustomersAsync(
            Arg.Is<CustomerListQuery>(q => q.PipelineId == PipelineId), null, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await this.Data.Customers.Received().GetCustomerTotalsAsync(false, Arg.Any<long>(), PipelineId, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await this.Data.Customers.Received().ListClosedDealsAsync(
            Arg.Is<ClosedDealQuery>(q => q.PipelineId == PipelineId), null, Arg.Any<CancellationToken>()).ConfigureAwait(true);

        await ChooseAsync(page, "crm-pipeline", this._support.PipelineId).ConfigureAwait(true);

        Assert.Equal([.. this._support.Stages.Select(static s => s.StageId.ToString())], await StepsShownAsync(page).ConfigureAwait(true));
        _ = await this.Data.Customers.Received().GetCustomerTotalsAsync(false, Arg.Any<long>(), this._support.PipelineId, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.EndsWith($"customers?pipeline={this._support.PipelineId}", this.Navigation.Uri, StringComparison.Ordinal);
        Assert.Contains("Khách Dung", (await page.ByIdAsync("crm-board").ConfigureAwait(true)).Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Khách An", (await page.ByIdAsync("crm-board").ConfigureAwait(true)).Text, StringComparison.Ordinal);
        Assert.All(this.Navigation.Visited, static v => Assert.DoesNotContain("sóc", Uri.UnescapeDataString(v), StringComparison.Ordinal));
        Assert.DoesNotContain(this.Js.Calls, static c => c.Arguments.Contains("Chăm sóc lại", StringComparison.Ordinal));
    }

    [Fact]
    public async Task List_ShowsEveryPipeline_AndNamesItBesideTheStep()
    {
        await this.SignInAsync(Reader, arrange: this.Two).ConfigureAwait(true);
        DomRenderer page = await this.RenderAsync<Customers>().ConfigureAwait(true);
        await this.OpenListAsync(page, "customers").ConfigureAwait(true);

        DomNode list = await page.ByIdAsync("crm-list").ConfigureAwait(true);
        Assert.Contains("Bán hàng · Mới", list.Text, StringComparison.Ordinal);
        Assert.Contains("Chăm sóc lại · Mới", list.Text, StringComparison.Ordinal);
        DomNode step = await page.ByIdAsync("crm-step").ConfigureAwait(true);
        Assert.Equal(["Bán hàng", "Chăm sóc lại"], step.All().Where(static n => n.Tag == "optgroup").Select(static n => n.Attribute("label")));
        Assert.Contains("Crm_AllPipelines", (await page.ByIdAsync("crm-pipeline").ConfigureAwait(true)).Text, StringComparison.Ordinal);

        await ChooseAsync(page, "crm-step", this.SupportNew.StageId).ConfigureAwait(true);

        // Choosing a step under every pipeline stays there.
        Assert.EndsWith($"customers?step={this.SupportNew.StageId}", this.Navigation.Uri, StringComparison.Ordinal);
        _ = await this.Data.Customers.Received().ListCustomersAsync(
            Arg.Is<CustomerListQuery>(q => q.PipelineId == Guid.Empty && q.StageId == this.SupportNew.StageId), null, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    // The list behind the board of this visit, as its links open it.
    private async Task OpenListAsync(DomRenderer page, string address)
    {
        ((CrmViewState)this.Provider.GetService(typeof(CrmViewState))!).ShowsList = true;
        await page.Dispatcher.InvokeAsync(() => this.Navigation.Go(address)).ConfigureAwait(true);
        _ = await page.ByIdAsync("crm-list").ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false, "step", "support", "support")]
    [InlineData(true, "step", "all", "support")]
    [InlineData(false, "other", "sales", "none")]
    [InlineData(true, "other", "sales", "none")]
    [InlineData(false, "unknown", "sales", "none")]
    [InlineData(true, "unknown", "all", "none")]
    [InlineData(false, "pipeline", "support", "none")]
    public async Task AnAddress_AsksTheServerWhatItMeans(bool list, string address, string pipeline, string step)
    {
        ArgumentNullException.ThrowIfNull(address);
        CustomerListQuery? asked = null;
        await this.SignInAsync(Reader, "customers", this.Two).ConfigureAwait(true);
        this.Data.Customers.When(static c => c.ListCustomersAsync(Arg.Any<CustomerListQuery>(), Arg.Any<CustomerPageKey?>(), Arg.Any<CancellationToken>()))
            .Do(call => asked = call.ArgAt<CustomerListQuery>(0));
        string target = address switch
        {
            "step" => $"customers?step={this.SupportNew.StageId}",
            "other" => $"customers?pipeline={PipelineId}&step={this.SupportNew.StageId}",
            "unknown" => $"customers?pipeline={Guid.CreateVersion7()}",
            _ => $"customers?pipeline={this._support.PipelineId}",
        };
        if (list)
        {
            // The list is behind the board of this visit: open it there, then follow the address.
            DomRenderer page = await this.RenderAsync<Customers>().ConfigureAwait(true);
            asked = null;
            await this.OpenListAsync(page, target).ConfigureAwait(true);
        }
        else
        {
            this.Navigation.Go(target);
            _ = await this.RenderAsync<Customers>().ConfigureAwait(true);
        }

        Assert.NotNull(asked);
        Assert.Equal(pipeline == "support" ? this._support.PipelineId : pipeline == "sales" ? PipelineId : Guid.Empty, asked.PipelineId);
        Assert.Equal(step == "support" ? this.SupportNew.StageId : Guid.Empty, asked.StageId);
    }

    [Theory]
    [InlineData(5, "2 Crm_Elsewhere")]
    [InlineData(3, null)]
    public async Task UnderOnePipeline_TheLineCountsTheOthers_AndLeadsToThemWithTheSameFilter(int everywhere, string? line)
    {
        DomRenderer page = await this.ShowAsync<Customers>(Reader, "customers?filter=overdue&mine=1", data =>
        {
            this.Two(data);
            _ = data.Customers.GetCustomerTotalsAsync(default, default, default, default).ReturnsForAnyArgs(call => Task.FromResult(
                new CustomerTotalsOutcome(OpStatus.Ok, 9, call.ArgAt<Guid>(2) == Guid.Empty ? everywhere : 3, 0, 0, [], 0, 0, 0)));
        }).ConfigureAwait(true);

        DomNode? shown = await page.FindAsync(static n => n.Attribute("id") == "crm-elsewhere").ConfigureAwait(true);
        Assert.Equal(line, shown?.Text.Trim());
        if (shown is null)
        {
            return;
        }

        this.Data.Customers.ClearReceivedCalls();
        await page.ClickAsync(shown).ConfigureAwait(true);

        Assert.EndsWith("customers?filter=overdue&mine=1", this.Navigation.Uri, StringComparison.Ordinal);
        _ = await this.Data.Customers.Received().ListCustomersAsync(
            Arg.Is<CustomerListQuery>(q => q.PipelineId == Guid.Empty && q.Filter == CustomerListFilter.Overdue && q.Mine), null, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        string list = (await page.ByIdAsync("crm-list").ConfigureAwait(true)).Text;
        Assert.Contains("Khách Dung", list, StringComparison.Ordinal);
        Assert.Contains("Khách Chi", list, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheLine_WithoutTheSecondRead_HasNoNumber_AndNoneWithAStepChosen()
    {
        DomRenderer page = await this.ShowAsync<Customers>(Reader, arrange: data =>
        {
            this.Two(data);
            _ = data.Customers.GetCustomerTotalsAsync(default, default, default, default).ReturnsForAnyArgs(call => Task.FromResult(
                call.ArgAt<Guid>(2) == Guid.Empty
                    ? new CustomerTotalsOutcome(OpStatus.RateLimited, 0, 0, 0, 0, [], 0, 0, 0)
                    : new CustomerTotalsOutcome(OpStatus.Ok, 3, 0, 0, 0, [], 0, 0, 0)));
        }).ConfigureAwait(true);

        Assert.Equal("Crm_ElsewhereSome", (await page.ByIdAsync("crm-elsewhere").ConfigureAwait(true)).Text.Trim());

        await ChooseAsync(page, "crm-step", Advise.StageId).ConfigureAwait(true);

        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "crm-elsewhere").ConfigureAwait(true));
    }

    [Theory]
    [InlineData("")]
    [InlineData("filter=overdue")]
    [InlineData("filter=today")]
    [InlineData("filter=none")]
    [InlineData("mine=1")]
    public async Task ClosingColumns_KeepTheirCardsUnderEveryFilter_AndACustomerWithSeveralDealsIsShownOnce_PerDeal(string filter)
    {
        DomRenderer page = await this.ShowAsync<Customers>(Reader, $"customers?{filter}&step={New.StageId}", data =>
        {
            data.ClosedRows.Add(data.An with { Deal = data.DealOf(data.An.ContactId, Quote.StageId, outcome: DealOutcome.Won) });
            data.ClosedRows.Add(data.An with { Deal = data.DealOf(data.An.ContactId, Quote.StageId, outcome: DealOutcome.Won) });
            data.ClosedRows.Add(data.Binh with { Deal = data.DealOf(data.Binh.ContactId, Quote.StageId, outcome: DealOutcome.Lost, reason: DealLostReason.Price) });
            _ = data.Customers.GetCustomerTotalsAsync(default, default, default, default).ReturnsForAnyArgs(
                Task.FromResult(new CustomerTotalsOutcome(OpStatus.Ok, 3, 1, 1, 0, [], 0, 2, 1)));
        }).ConfigureAwait(true);

        DomNode[] closed = [.. (await page.NodesAsync().ConfigureAwait(true)).Where(static n => n.HasClass("board__col--closed"))];

        Assert.Equal(["Won", "Lost"], closed.Select(static c => c.Attribute("data-outcome")));
        Assert.Equal(["2", "1"], closed.Select(static c => c.All().Single(n => n.HasClass("board__count")).Text.Trim()));
        Assert.Equal(2, closed[0].All().Count(static n => n.HasClass("crm-card--closed")));
        Assert.Contains("Crm_Reason_Price", closed[1].Text, StringComparison.Ordinal);
        Assert.Contains("Crm_Last30Days", closed[0].Text, StringComparison.Ordinal);
        Assert.DoesNotContain("₫", string.Concat(closed.Select(static c => c.Text)), StringComparison.Ordinal);
        Assert.DoesNotContain(closed.SelectMany(static c => c.All()), static n => n.Attribute("draggable") == "true");
    }

    [Fact]
    public async Task Winning_AsksForTheValue_SendsNothingBefore_AndTheCardStaysUntilTheServerSaysYes()
    {
        DomRenderer page = await this.ShowAsync<Customers>(Handler).ConfigureAwait(true);
        TaskCompletionSource<DealWriteOutcome> answer = new();
        _ = this.Data.Deals.CloseDealAsWonAsync(default, default, default, default).ReturnsForAnyArgs(answer.Task);

        await DragToAsync(page, "Khách An", "Won").ConfigureAwait(true);
        Assert.Equal("2000000", new string([.. (await page.ByIdAsync("close-amount").ConfigureAwait(true)).Attribute("value")!.Where(char.IsDigit)]));
        await page.ClickAsync(await page.ByIdAsync("close-cancel").ConfigureAwait(true)).ConfigureAwait(true);
        _ = await this.Data.Deals.DidNotReceiveWithAnyArgs().CloseDealAsWonAsync(default, default, default, default).ConfigureAwait(true);

        await page.ClickAsync((await page.FindAsync(static n => n.HasClass("act-won")).ConfigureAwait(true))!).ConfigureAwait(true);
        await page.RaiseAsync(await page.ByIdAsync("close-amount").ConfigureAwait(true), "oninput", new ChangeEventArgs { Value = string.Empty }).ConfigureAwait(true);
        await ConfirmAsync(page).ConfigureAwait(true);
        Assert.Contains("Crm_Error_Amount", (await page.ByIdAsync("close-amount-error").ConfigureAwait(true)).Text, StringComparison.Ordinal);
        _ = await this.Data.Deals.DidNotReceiveWithAnyArgs().CloseDealAsWonAsync(default, default, default, default).ConfigureAwait(true);

        await page.RaiseAsync(await page.ByIdAsync("close-amount").ConfigureAwait(true), "oninput", new ChangeEventArgs { Value = "0" }).ConfigureAwait(true);
        Task confirm = ConfirmAsync(page);

        _ = await this.Data.Deals.Received(1).CloseDealAsWonAsync(this.Data.An.Deal!.DealId, 1, 0, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Contains("Khách An", (await ColumnAsync(page, New.StageId).ConfigureAwait(true)).Text, StringComparison.Ordinal);
        answer.SetResult(new DealWriteOutcome(OpStatus.Ok, this.Data.An.Deal with { Outcome = DealOutcome.Won, Version = 2 }));
        await confirm.ConfigureAwait(true);

        Assert.DoesNotContain("Khách An", (await ColumnAsync(page, New.StageId).ConfigureAwait(true)).Text, StringComparison.Ordinal);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "close-title").ConfigureAwait(true));
        Assert.Equal(["Toast_DealWon"], this.Toasts);
    }

    [Theory]
    [InlineData(DealLostReason.Price)]
    [InlineData(DealLostReason.NotNow)]
    [InlineData(DealLostReason.BoughtElsewhere)]
    [InlineData(DealLostReason.NoAnswer)]
    [InlineData(DealLostReason.Other)]
    public async Task Losing_NeedsAReason_AndSendsTheOneChosen(DealLostReason reason)
    {
        DomRenderer page = await this.ShowAsync<Customers>(Handler).ConfigureAwait(true);
        _ = this.Data.Deals.CloseDealAsLostAsync(default, default, default, default).ReturnsForAnyArgs(
            Task.FromResult(new DealWriteOutcome(OpStatus.Ok, this.Data.An.Deal! with { Outcome = DealOutcome.Lost, Version = 2 })));

        await DragToAsync(page, "Khách An", "Lost").ConfigureAwait(true);
        await ConfirmAsync(page).ConfigureAwait(true);
        Assert.Contains("Crm_Error_Reason", (await page.ByIdAsync("close-reason-error").ConfigureAwait(true)).Text, StringComparison.Ordinal);
        _ = await this.Data.Deals.DidNotReceiveWithAnyArgs().CloseDealAsLostAsync(default, default, default, default).ConfigureAwait(true);

        await page.RaiseAsync(await page.ByIdAsync("close-reason-" + reason).ConfigureAwait(true), "onchange", new ChangeEventArgs { Value = "on" }).ConfigureAwait(true);
        await ConfirmAsync(page).ConfigureAwait(true);

        _ = await this.Data.Deals.Received(1).CloseDealAsLostAsync(this.Data.An.Deal!.DealId, 1, reason, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal(["Toast_DealLost"], this.Toasts);
    }

    [Fact]
    public async Task AStaleClose_KeepsTheCard_AndSaysWhy()
    {
        DomRenderer page = await this.ShowAsync<Customers>(Handler).ConfigureAwait(true);
        _ = this.Data.Deals.CloseDealAsWonAsync(default, default, default, default).ReturnsForAnyArgs(
            Task.FromResult(new DealWriteOutcome(OpStatus.Stale, this.Data.An.Deal! with { Version = 5 })));

        await DragToAsync(page, "Khách An", "Won").ConfigureAwait(true);
        await ConfirmAsync(page).ConfigureAwait(true);

        Assert.Contains("Crm_Error_Stale", (await page.ByIdAsync("close-error").ConfigureAwait(true)).Text, StringComparison.Ordinal);
        Assert.Contains("Khách An", (await ColumnAsync(page, New.StageId).ConfigureAwait(true)).Text, StringComparison.Ordinal);
        Assert.Empty(this.Toasts);
    }

    [Fact]
    public async Task MovingToAnotherPipeline_AsksForTheStep_AndTheCardLeaves()
    {
        DomRenderer page = await this.ShowAsync<Customers>(Handler, arrange: this.Two).ConfigureAwait(true);
        _ = this.Data.Deals.MoveDealStageAsync(default, default, default, default).ReturnsForAnyArgs(
            Task.FromResult(new DealWriteOutcome(OpStatus.Ok, this.Data.An.Deal! with { StageId = this.SupportNew.StageId, Version = 2 })));

        await page.ClickAsync((await CardAsync(page, "Khách An").ConfigureAwait(true)).All().Single(static n => n.HasClass("act-move-pipeline"))).ConfigureAwait(true);
        Assert.Equal([this._support.PipelineId.ToString()], Options(await page.ByIdAsync("move-pipeline").ConfigureAwait(true)));
        Assert.Equal(this.SupportNew.StageId.ToString(), (await page.ByIdAsync("move-step").ConfigureAwait(true)).Attribute("value"));
        await page.RaiseAsync((await page.FindAsync(static n => n.Tag == "form").ConfigureAwait(true))!, "onsubmit", EventArgs.Empty).ConfigureAwait(true);

        _ = await this.Data.Deals.Received(1).MoveDealStageAsync(this.Data.An.Deal!.DealId, 1, this.SupportNew.StageId, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.DoesNotContain("Khách An", (await page.ByIdAsync("crm-board").ConfigureAwait(true)).Text, StringComparison.Ordinal);
        Assert.Equal(["Toast_DealMoved"], this.Toasts);
        Assert.Empty(this.Js.Focused);
    }

    [Theory]
    [InlineData("sales", false)]
    [InlineData("support", true)]
    public async Task MovingInto_APipelineNotToBeUsed_IsNotOffered_ButMovingOutOfOneIs(string shown, bool offered)
    {
        DomRenderer page = await this.ShowAsync<Customers>(Handler, arrange: data =>
        {
            this._support = data.AddSupport(canUse: false);
            _ = data.AddCustomer("Khách Dung", this._support.Stages[0]);
        }).ConfigureAwait(true);
        if (shown == "support")
        {
            await ChooseAsync(page, "crm-pipeline", this._support.PipelineId).ConfigureAwait(true);
        }

        Assert.Equal(offered, (await page.NodesAsync().ConfigureAwait(true)).Any(static n => n.HasClass("act-move-pipeline")));
        // Inside the pipeline a card still moves, whether or not the member may move customers into it.
        Assert.Contains(await page.NodesAsync().ConfigureAwait(true), static n => n.HasClass("act-move"));
    }

    [Fact]
    public async Task WithoutTheHandleRight_TheClosingColumnsAreThere_AndNothingChanges()
    {
        DomRenderer page = await this.ShowAsync<Customers>(Reader, arrange: this.Two).ConfigureAwait(true);

        _ = await page.ByIdAsync("crm-pipeline").ConfigureAwait(true);
        Assert.Equal(2, (await page.NodesAsync().ConfigureAwait(true)).Count(static n => n.HasClass("board__col--closed")));
        Assert.DoesNotContain(await page.NodesAsync().ConfigureAwait(true), static n => n.HasClass("act-won") || n.HasClass("act-move-pipeline"));
    }

    [Fact]
    public async Task APushedDealOfAnotherPipeline_LeavesTheBoardAtOnce_AndAChangeOfStepsDoesNotEmptyIt()
    {
        DomRenderer page = await this.ShowAsync<Customers>(Reader, arrange: this.Two).ConfigureAwait(true);

        await page.Dispatcher.InvokeAsync(() => this.Data.PushDeal!(this.Data.An.Deal! with { StageId = this.SupportNew.StageId, Version = 2 })).ConfigureAwait(true);
        Assert.DoesNotContain("Khách An", (await page.ByIdAsync("crm-board").ConfigureAwait(true)).Text, StringComparison.Ordinal);

        await page.Dispatcher.InvokeAsync(this.Data.Stages.Announce).ConfigureAwait(true);
        Assert.Contains("Khách Bình", (await page.ByIdAsync("crm-board").ConfigureAwait(true)).Text, StringComparison.Ordinal);
        Assert.Equal(3, (await StepsShownAsync(page).ConfigureAwait(true)).Count());
    }

    [Theory]
    [InlineData(true, "Bán hàng (Đồng Nghiệp)")]
    [InlineData(false, "Bán hàng (Pipeline_AMember)")]
    public async Task SomebodysPipelineOfTheSameName_IsToldApart(bool directory, string expected)
    {
        DomRenderer page = await this.ShowAsync<Customers>(directory ? Lead : Reader, arrange: data =>
        {
            Guid id = Guid.CreateVersion7();
            data.Use(Sales([New, Advise]), new DealPipelineSnapshot(
                id, "Bán hàng", 1, false, Colleague, false, [], false, false, false, [New with { StageId = Guid.CreateVersion7(), PipelineId = id }]));
        }).ConfigureAwait(true);

        DomNode chooser = await page.ByIdAsync("crm-pipeline").ConfigureAwait(true);

        Assert.Equal(["Bán hàng", expected], chooser.All().Where(static n => n.Tag == "option").Select(static n => n.Text.Trim()));
    }

    [Fact]
    public async Task Tasks_ListEveryTask_WhateverPipelineWasChosenOnTheBoard()
    {
        DomRenderer board = await this.ShowAsync<Customers>(Reader, arrange: this.Two).ConfigureAwait(true);
        await ChooseAsync(board, "crm-pipeline", this._support.PipelineId).ConfigureAwait(true);
        this.Data.Customers.ClearReceivedCalls();

        DomRenderer page = await this.RenderAsync<Tasks>().ConfigureAwait(true);

        string text = (await page.NodesAsync().ConfigureAwait(true))[0].Text;
        Assert.Contains("Khách Dung", text, StringComparison.Ordinal);
        Assert.Contains("Khách An", text, StringComparison.Ordinal);
        Assert.Contains("Khách Chi", text, StringComparison.Ordinal);
        _ = await this.Data.Customers.Received().ListCustomersAsync(
            Arg.Is<CustomerListQuery>(q => q.PipelineId == Guid.Empty && q.StageId == Guid.Empty), null, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await this.Data.Customers.DidNotReceive().ListCustomersAsync(
            Arg.Is<CustomerListQuery>(q => q.PipelineId != Guid.Empty), Arg.Any<CustomerPageKey?>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await this.Data.Customers.DidNotReceiveWithAnyArgs().ListClosedDealsAsync(default!, default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task Record_ShowsItsPipeline_AndOnlyThatOnesSteps()
    {
        DomRenderer page = await this.RecordAsync(Handler, data =>
        {
            this.Two(data);
            data.ContactDeals = [data.An.Deal! with { StageId = this._support.Stages[0].StageId }];
        }).ConfigureAwait(true);

        Assert.Equal("Chăm sóc lại", (await page.ByIdAsync("record-pipeline").ConfigureAwait(true)).Text.Trim());
        Assert.Equal(
            [.. this._support.Stages.Select(static s => s.StageId.ToString())],
            (await page.NodesAsync().ConfigureAwait(true)).Where(static n => n.Has("data-stage")).Select(static n => n.Attribute("data-stage")));
    }

    [Fact]
    public async Task Record_StartingCare_AsksWhichPipeline_StandingOnTheOneLastSeen()
    {
        DomRenderer page = await this.RecordAsync(Handler, data =>
        {
            this.Two(data);
            data.ContactDeals = [];
        }).ConfigureAwait(true);
        ((CrmViewState)this.Provider.GetService(typeof(CrmViewState))!).BoardPipelineId = this._support.PipelineId;
        _ = this.Data.Deals.OpenDealAsync(default, default, default, default).ReturnsForAnyArgs(
            Task.FromResult(new DealWriteOutcome(OpStatus.Ok, this.Data.DealOf(this.Data.An.ContactId, this.SupportNew.StageId))));

        await page.ClickAsync(await page.ByIdAsync("record-start").ConfigureAwait(true)).ConfigureAwait(true);
        Assert.Equal(this._support.PipelineId.ToString(), (await page.ByIdAsync("start-pipeline").ConfigureAwait(true)).Attribute("value"));
        _ = await this.Data.Deals.DidNotReceiveWithAnyArgs().OpenDealAsync(default, default, default, default).ConfigureAwait(true);
        await page.RaiseAsync((await page.FindAsync(static n => n.Tag == "form" && n.All().Any(c => c.Attribute("id") == "start-pipeline")).ConfigureAwait(true))!, "onsubmit", EventArgs.Empty).ConfigureAwait(true);

        _ = await this.Data.Deals.Received(1).OpenDealAsync(this.Data.An.ContactId, Arg.Any<Guid>(), this._support.PipelineId, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Record_WhosePipelineWasArchivedElsewhere_ShowsTheNewOneAndItsStep()
    {
        DomRenderer page = await this.RecordAsync(Handler, this.Two).ConfigureAwait(true);
        Assert.Equal("Bán hàng", (await page.ByIdAsync("record-pipeline").ConfigureAwait(true)).Text.Trim());
        this.Data.ContactDeals = [this.Data.An.Deal! with { StageId = this.SupportNew.StageId, Version = 2 }];
        DealPipelineSnapshot third = this._support with { PipelineId = Guid.CreateVersion7(), Name = "Khác", Stages = [] };

        await page.Dispatcher.InvokeAsync(() =>
        {
            this.Data.Use(Sales([New, Advise, Quote]) with { IsArchived = true, IsDefault = false }, this._support with { IsDefault = true }, third);
            this.Data.Stages.Announce();
        }).ConfigureAwait(true);

        Assert.Equal("Chăm sóc lại", (await page.ByIdAsync("record-pipeline").ConfigureAwait(true)).Text.Trim());
        Assert.Equal(
            this.SupportNew.StageId.ToString(),
            (await page.FindAsync(static n => n.Attribute("aria-current") == "step").ConfigureAwait(true))?.Attribute("data-stage"));
    }

    [Fact]
    public async Task LosingTheReadRight_DropsTheDialog_TheClosedCards_AndTheNames()
    {
        DomRenderer page = await this.ShowAsync<Customers>(Handler, arrange: data =>
        {
            this.Two(data);
            data.ClosedRows.Add(data.Binh with { DisplayName = "Khách Đóng", Deal = data.DealOf(data.Binh.ContactId, Quote.StageId, outcome: DealOutcome.Won) });
        }).ConfigureAwait(true);
        await DragToAsync(page, "Khách An", "Won").ConfigureAwait(true);

        await page.Dispatcher.InvokeAsync(() => this.Data.PushPermissions!([])).ConfigureAwait(true);

        IReadOnlyList<DomNode> nodes = await page.NodesAsync().ConfigureAwait(true);
        Assert.DoesNotContain(nodes, static n => n.Attribute("id") == "close-title");
        Assert.DoesNotContain(nodes, static n => n.Text.Contains("Khách", StringComparison.Ordinal) || n.Text.Contains("Chăm sóc lại", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AClose_WhoseAnswerWasLost_KeepsTheDialogAndTheCard()
    {
        DomRenderer page = await this.ShowAsync<Customers>(Handler).ConfigureAwait(true);
        _ = this.Data.Deals.CloseDealAsWonAsync(default, default, default, default)
            .ReturnsForAnyArgs<Task<DealWriteOutcome>>(static _ => throw new IOException("gone"));

        await DragToAsync(page, "Khách An", "Won").ConfigureAwait(true);
        await ConfirmAsync(page).ConfigureAwait(true);

        Assert.Contains("Error_Network", (await page.ByIdAsync("close-error").ConfigureAwait(true)).Text, StringComparison.Ordinal);
        Assert.Contains("Khách An", (await ColumnAsync(page, New.StageId).ConfigureAwait(true)).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AChangeOfTheDefaultPipeline_LeavesTheBoardOfAnotherAlone()
    {
        DomRenderer page = await this.ShowAsync<Customers>(Reader, arrange: this.Two).ConfigureAwait(true);
        await ChooseAsync(page, "crm-pipeline", this._support.PipelineId).ConfigureAwait(true);

        await page.Dispatcher.InvokeAsync(() =>
        {
            this.Data.Use(Sales([New with { Name = "Đổi tên" }, Advise]), this._support);
            this.Data.Stages.Announce();
        }).ConfigureAwait(true);

        Assert.Equal([.. this._support.Stages.Select(static s => s.StageId.ToString())], await StepsShownAsync(page).ConfigureAwait(true));
        DomNode board = await page.ByIdAsync("crm-board").ConfigureAwait(true);
        Assert.Contains("Khách Dung", board.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Đổi tên", board.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheChosenPipeline_SurvivesAReload_Back_AndATripThroughTheBook()
    {
        DomRenderer page = await this.ShowAsync<Customers>(Reader, arrange: this.Two).ConfigureAwait(true);
        await ChooseAsync(page, "crm-pipeline", this._support.PipelineId).ConfigureAwait(true);
        string chosen = this.Navigation.Uri;

        await page.ClickAsync(await page.ByIdAsync("crm-view-book").ConfigureAwait(true)).ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("crm-view-board").ConfigureAwait(true)).ConfigureAwait(true);
        Assert.Equal(this._support.PipelineId.ToString(), (await page.ByIdAsync("crm-pipeline").ConfigureAwait(true)).Attribute("value"));

        // A reload: a new page on the same address.
        DomRenderer reloaded = await this.RenderAsync<Customers>().ConfigureAwait(true);
        Assert.Equal(this._support.PipelineId.ToString(), (await reloaded.ByIdAsync("crm-pipeline").ConfigureAwait(true)).Attribute("value"));

        await ChooseAsync(reloaded, "crm-pipeline", PipelineId).ConfigureAwait(true);
        await reloaded.Dispatcher.InvokeAsync(() => this.Navigation.Go(chosen)).ConfigureAwait(true);
        Assert.Equal([.. this._support.Stages.Select(static s => s.StageId.ToString())], await StepsShownAsync(reloaded).ConfigureAwait(true));
    }

    [Fact]
    public async Task AFurtherClosedPage_ThatArrivesAfterADealWasReopened_DoesNotBringItsCardBack()
    {
        TaskCompletionSource<ClosedDealListOutcome> late = new();
        CustomerSnapshot reopened = default!;
        CustomerSnapshot older = default!;
        DomRenderer page = await this.ShowAsync<Customers>(Reader, arrange: data =>
        {
            reopened = data.An with { DisplayName = "Khách Mở Lại", Deal = data.DealOf(data.An.ContactId, Quote.StageId, outcome: DealOutcome.Won) };
            older = data.Binh with { DisplayName = "Khách Cũ Hơn", Deal = data.DealOf(data.Binh.ContactId, Quote.StageId, outcome: DealOutcome.Won) };
            _ = data.Customers.ListClosedDealsAsync(default!, default, default).ReturnsForAnyArgs(call =>
                call.ArgAt<ClosedDealQuery>(0) is not { Outcome: DealOutcome.Won }
                    ? Task.FromResult(new ClosedDealListOutcome(OpStatus.Ok, [], null))
                    : call.ArgAt<ClosedDealPageKey?>(1) is null
                        ? Task.FromResult(new ClosedDealListOutcome(OpStatus.Ok, [reopened], new ClosedDealPageKey(Guid.CreateVersion7(), 1)))
                        : late.Task);
        }).ConfigureAwait(true);

        Task more = page.ClickAsync((await page.FindAsync(static n => n.HasClass("act-more-closed")).ConfigureAwait(true))!);
        await page.Dispatcher.InvokeAsync(() => this.Data.PushDeal!(reopened.Deal! with { Outcome = DealOutcome.Open, ClosedAtUnixMs = 0, Version = 2 })).ConfigureAwait(true);
        // The late page still holds the deal as it was closed.
        late.SetResult(new ClosedDealListOutcome(OpStatus.Ok, [reopened, older], null));
        await more.ConfigureAwait(true);

        string won = (await page.NodesAsync().ConfigureAwait(true)).Single(static n => n.Attribute("data-outcome") == "Won").Text;
        Assert.Contains("Khách Cũ Hơn", won, StringComparison.Ordinal);
        Assert.DoesNotContain("Khách Mở Lại", won, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(OpStatus.NotFound, true)]
    [InlineData(OpStatus.Unavailable, false)]
    public async Task Record_AStartRefusedForItsPipeline_ReadsThePipelinesAgain(OpStatus status, bool readAgain)
    {
        DomRenderer page = await this.RecordAsync(Handler, data =>
        {
            this.Two(data);
            data.ContactDeals = [];
        }).ConfigureAwait(true);
        _ = this.Data.Deals.OpenDealAsync(default, default, default, default).ReturnsForAnyArgs(
            Task.FromResult(new DealWriteOutcome(status, null)));
        await page.ClickAsync(await page.ByIdAsync("record-start").ConfigureAwait(true)).ConfigureAwait(true);
        this.Data.Stages.Client.ClearReceivedCalls();

        await page.RaiseAsync((await page.FindAsync(static n => n.Tag == "form" && n.All().Any(c => c.Attribute("id") == "start-pipeline")).ConfigureAwait(true))!, "onsubmit", EventArgs.Empty).ConfigureAwait(true);

        _ = await this.Data.Stages.Client.Received(readAgain ? 1 : 0).ListDealPipelinesAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(OpStatus.NotFound, true)]
    [InlineData(OpStatus.Unavailable, false)]
    public async Task AMoveRefusedForItsPipeline_ReadsThePipelinesAgain(OpStatus status, bool readAgain)
    {
        DomRenderer page = await this.ShowAsync<Customers>(Handler, arrange: this.Two).ConfigureAwait(true);
        _ = this.Data.Deals.MoveDealStageAsync(default, default, default, default).ReturnsForAnyArgs(
            Task.FromResult(new DealWriteOutcome(status, null)));
        await page.ClickAsync((await CardAsync(page, "Khách An").ConfigureAwait(true)).All().Single(static n => n.HasClass("act-move-pipeline"))).ConfigureAwait(true);
        this.Data.Stages.Client.ClearReceivedCalls();

        await page.RaiseAsync((await page.FindAsync(static n => n.Tag == "form").ConfigureAwait(true))!, "onsubmit", EventArgs.Empty).ConfigureAwait(true);

        _ = await this.Data.Stages.Client.Received(readAgain ? 1 : 0).ListDealPipelinesAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheStartDialog_WhosePipelineLeftUse_SaysSo_AndStandsOnAnotherOrCloses(bool anotherLeft)
    {
        DomRenderer page = await this.RecordAsync(Handler, data =>
        {
            this.Two(data);
            data.ContactDeals = [];
        }).ConfigureAwait(true);
        ((CrmViewState)this.Provider.GetService(typeof(CrmViewState))!).BoardPipelineId = this._support.PipelineId;
        await page.ClickAsync(await page.ByIdAsync("record-start").ConfigureAwait(true)).ConfigureAwait(true);
        Assert.Equal(this._support.PipelineId.ToString(), (await page.ByIdAsync("start-pipeline").ConfigureAwait(true)).Attribute("value"));

        await page.Dispatcher.InvokeAsync(() =>
        {
            this.Data.Use(Sales([New]) with { CanUse = anotherLeft }, this._support with { CanUse = false });
            this.Data.Stages.Announce();
        }).ConfigureAwait(true);

        if (anotherLeft)
        {
            Assert.Equal(PipelineId.ToString(), (await page.ByIdAsync("start-pipeline").ConfigureAwait(true)).Attribute("value"));
            Assert.Contains("Crm_Error_Target", (await page.ByIdAsync("start-error").ConfigureAwait(true)).Text, StringComparison.Ordinal);
        }
        else
        {
            Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "start-pipeline").ConfigureAwait(true));
            Assert.Contains("Crm_Error_Target", (await page.ByIdAsync("record-error").ConfigureAwait(true)).Text, StringComparison.Ordinal);
        }

        _ = await this.Data.Deals.DidNotReceiveWithAnyArgs().OpenDealAsync(default, default, default, default).ConfigureAwait(true);
    }

    private async Task<DomRenderer> RecordAsync(string[] permissions, Action<CrmData> arrange)
    {
        await this.SignInAsync(permissions, "customers", arrange).ConfigureAwait(true);
        return await this.RenderAsync<CustomerRecord>(
            new Dictionary<string, object?> { [nameof(CustomerRecord.ContactId)] = this.Data.An.ContactId }).ConfigureAwait(true);
    }

    private static async Task ChooseAsync(DomRenderer page, string id, Guid value)
        => await page.RaiseAsync(await page.ByIdAsync(id).ConfigureAwait(false), "onchange", new ChangeEventArgs { Value = value.ToString() }).ConfigureAwait(false);

    private static IEnumerable<string?> Options(DomNode select)
        => select.All().Where(static n => n.Tag == "option").Select(static n => n.Attribute("value"));

    private static async Task<IEnumerable<string?>> StepsShownAsync(DomRenderer page)
        => (await page.NodesAsync().ConfigureAwait(false)).Where(static n => n.HasClass("board__col") && n.Has("data-stage")).Select(static n => n.Attribute("data-stage"));

    private static async Task<DomNode> ColumnAsync(DomRenderer page, Guid stageId)
        => (await page.NodesAsync().ConfigureAwait(false)).Single(n => n.HasClass("board__col") && n.Attribute("data-stage") == stageId.ToString());

    private static async Task<DomNode> CardAsync(DomRenderer page, string name)
        => (await page.NodesAsync().ConfigureAwait(false)).Single(n => n.HasClass("crm-card") && n.Text.Contains(name, StringComparison.Ordinal));

    private static async Task DragToAsync(DomRenderer page, string name, string outcome)
    {
        await page.RaiseAsync(await CardAsync(page, name).ConfigureAwait(true), "ondragstart", new DragEventArgs()).ConfigureAwait(true);
        DomNode column = (await page.NodesAsync().ConfigureAwait(true)).Single(n => n.Attribute("data-outcome") == outcome);
        await page.RaiseAsync(column, "ondrop", new DragEventArgs()).ConfigureAwait(true);
    }

    private static async Task ConfirmAsync(DomRenderer page)
        => await page.RaiseAsync((await page.FindAsync(static n => n.Tag == "form").ConfigureAwait(false))!, "onsubmit", EventArgs.Empty).ConfigureAwait(false);
}
