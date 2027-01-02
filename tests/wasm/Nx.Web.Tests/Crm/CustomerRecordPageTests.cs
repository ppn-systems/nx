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
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Contracts.Omnichannel.FollowUps;
using Nx.Socket.Omnichannel.Contacts;
using Nx.Socket.Omnichannel.Customers;
using Nx.Web.Pages.Crm;
using Nx.Web.ViewModels.Screens.Crm;
using Nx.Web.ViewModels.Session;
using Xunit;
using static Nx.Web.Tests.Crm.FakeDealStages;

namespace Nx.Web.Tests.Crm;

/// <summary>The record of one customer.</summary>
[SuppressMessage("Usage", "BL0006", Justification = "DomRenderer is a renderer; disposing it names that type.")]
[SuppressMessage("Reliability", "CA2000", Justification = "The harness disposes every page it shows.")]
public sealed class CustomerRecordPageTests : CrmHarness
{
    [Fact]
    public async Task TheRecord_ShowsTheCustomer_WithThePhoneMaskedUntilAskedFor_AndNoMessage()
    {
        DomRenderer page = await this.RecordAsync(Lead).ConfigureAwait(true);

        Assert.Equal("Khách An", (await page.ByIdAsync("record-name").ConfigureAwait(true)).Text.Trim());
        Assert.Equal("09•• ••• 123", (await page.ByIdAsync("record-phone").ConfigureAwait(true)).Text.Trim());
        string all = await TextAsync(page).ConfigureAwait(true);
        Assert.DoesNotContain(CrmData.Phone, all, StringComparison.Ordinal);
        Assert.DoesNotContain("bí mật", all, StringComparison.Ordinal);
        Assert.Contains("Crm_InCharge", all, StringComparison.Ordinal);
        Assert.Contains("Khách quen", all, StringComparison.Ordinal);
        Assert.Contains("Cần khóa học", all, StringComparison.Ordinal);
        Assert.DoesNotContain("2.000.000", all, StringComparison.Ordinal);
        Assert.Contains("gọi lại buổi sáng", all, StringComparison.Ordinal);
        Assert.Equal(New.StageId.ToString(), await CurrentStepAsync(page).ConfigureAwait(true));
        Assert.Equal("customers", (await page.ByIdAsync("record-back").ConfigureAwait(true)).Attribute("href"));

        await page.ClickAsync(await page.ByIdAsync("record-show-phone").ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Equal(CrmData.Phone, (await page.ByIdAsync("record-phone").ConfigureAwait(true)).Text.Trim());
    }

    [Fact]
    public async Task TheHeadOfTheRecord_NamesWhoIsInCharge()
    {
        CultureInfo previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi-VN");
        try
        {
            this.Translated = true;
            DomRenderer page = await this.RecordAsync(Lead).ConfigureAwait(true);

            Assert.EndsWith("Đồng Nghiệp phụ trách", (await page.ByIdAsync("record-head").ConfigureAwait(true)).Text.Trim(), StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public async Task TheWayBack_LeadsToTheFiltersLeft()
    {
        DomRenderer page = await this.RecordAsync(Reader, after: () => this.Provider.GetService(typeof(CrmViewState)) is CrmViewState view
            ? view.Query = new CrmQuery(Mine: true)
            : null).ConfigureAwait(true);

        Assert.Equal("customers?mine=1", (await page.ByIdAsync("record-back").ConfigureAwait(true)).Attribute("href"));
    }

    [Fact]
    public async Task WithoutTheHandleRight_OnlyThePhoneCanBeAskedFor()
    {
        DomRenderer page = await this.RecordAsync(Reader, data => data.ContactDeals =
            [data.An.Deal!, data.DealOf(data.An.ContactId, New.StageId, outcome: DealOutcome.Lost, reason: DealLostReason.Price)]).ConfigureAwait(true);

        IReadOnlyList<DomNode> nodes = await page.NodesAsync().ConfigureAwait(true);

        // Showing the amount of a closed deal changes nothing, so it is offered too, and so is folding a part.
        Assert.Equal(["record-show-phone"], nodes.Where(static n => n.Tag == "button" && !n.HasClass("act-amount") && !n.HasClass("fold__toggle") && !n.HasClass("act-fold-all") && !n.HasClass("act-more")).Select(static n => n.Attribute("id")));
        Assert.DoesNotContain(nodes, static n => n.Tag is "select" or "input" or "form");
    }

    [Fact]
    public async Task TheStep_IsMovedWithTheVersionShown()
    {
        DomRenderer page = await this.RecordAsync(Handler).ConfigureAwait(true);

        await PressStepAsync(page, Quote.StageId).ConfigureAwait(true);

        _ = await this.Data.Deals.Received(1).MoveDealStageAsync(this.Data.An.Deal!.DealId, 1, Quote.StageId, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task TheNeedAndTheValue_AreSaved_AndWrongOnesAreNotSent()
    {
        DomRenderer page = await this.RecordAsync(Handler).ConfigureAwait(true);
        _ = this.Data.Deals.UpdateDealAsync(default, default, default!, default, default)
            .ReturnsForAnyArgs(Task.FromResult(new DealWriteOutcome(OpStatus.Ok, this.Data.An.Deal! with { Version = 2 })));
        await page.ClickAsync(await page.ByIdAsync("record-edit").ConfigureAwait(true)).ConfigureAwait(true);

        await TypeAsync(page, "record-amount", "mười triệu").ConfigureAwait(true);
        await SubmitAsync(page, "record-need-form").ConfigureAwait(true);
        Assert.Equal("Crm_Error_Amount", (await page.ByIdAsync("record-amount-error").ConfigureAwait(true)).Text.Trim());

        await TypeAsync(page, "record-amount", "1.500.000").ConfigureAwait(true);
        await TypeAsync(page, "record-need", new string('a', CrmText.MaxNeedLength + 1)).ConfigureAwait(true);
        await SubmitAsync(page, "record-need-form").ConfigureAwait(true);
        Assert.Equal("Crm_Error_Need", (await page.ByIdAsync("record-need-error").ConfigureAwait(true)).Text.Trim());
        _ = await this.Data.Deals.DidNotReceiveWithAnyArgs().UpdateDealAsync(default, default, default!, default, default).ConfigureAwait(true);

        await TypeAsync(page, "record-need", "  Khóa tối  ").ConfigureAwait(true);
        await SubmitAsync(page, "record-need-form").ConfigureAwait(true);

        _ = await this.Data.Deals.Received(1).UpdateDealAsync(this.Data.An.Deal!.DealId, 1, "Khóa tối", 1_500_000, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "record-need-form").ConfigureAwait(true));
    }

    [Fact]
    public async Task Winning_AsksInTheClosingDialog_AndNeedsAnAmount()
    {
        DomRenderer page = await this.RecordAsync(Handler).ConfigureAwait(true);
        _ = this.Data.Deals.CloseDealAsWonAsync(default, default, default, default)
            .ReturnsForAnyArgs(Task.FromResult(new DealWriteOutcome(OpStatus.Ok, this.Data.An.Deal! with { Outcome = DealOutcome.Won, Version = 2 })));
        await page.ClickAsync(await page.ByIdAsync("record-won").ConfigureAwait(true)).ConfigureAwait(true);

        await page.RaiseAsync(await page.ByIdAsync("close-amount").ConfigureAwait(true), "oninput", new ChangeEventArgs { Value = string.Empty }).ConfigureAwait(true);
        await SubmitFirstAsync(page).ConfigureAwait(true);
        Assert.Equal("Crm_Error_Amount", (await page.ByIdAsync("close-amount-error").ConfigureAwait(true)).Text.Trim());
        _ = await this.Data.Deals.DidNotReceiveWithAnyArgs().CloseDealAsWonAsync(default, default, default, default).ConfigureAwait(true);

        await page.RaiseAsync(await page.ByIdAsync("close-amount").ConfigureAwait(true), "oninput", new ChangeEventArgs { Value = "3000000" }).ConfigureAwait(true);
        await SubmitFirstAsync(page).ConfigureAwait(true);

        _ = await this.Data.Deals.Received(1).CloseDealAsWonAsync(this.Data.An.Deal!.DealId, 1, 3_000_000, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal(["Toast_DealWon"], this.Toasts);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "close-amount").ConfigureAwait(true));
    }

    [Theory]
    [InlineData(DealLostReason.Price, false)]
    [InlineData(DealLostReason.NotNow, true)]
    public async Task Losing_SendsTheReason_AndNotNowOffersATaskAMonthAhead(DealLostReason reason, bool offered)
    {
        DomRenderer page = await this.RecordAsync(Handler, static data => data.OpenTask = null).ConfigureAwait(true);
        _ = this.Data.Deals.CloseDealAsLostAsync(default, default, default, default)
            .ReturnsForAnyArgs(Task.FromResult(new DealWriteOutcome(OpStatus.Ok, this.Data.An.Deal! with { Outcome = DealOutcome.Lost, Version = 2 })));
        await page.ClickAsync(await page.ByIdAsync("record-lost").ConfigureAwait(true)).ConfigureAwait(true);
        IReadOnlyList<DomNode> nodes = await page.NodesAsync().ConfigureAwait(true);
        Assert.Equal(
            ["close-reason-Price", "close-reason-NotNow", "close-reason-BoughtElsewhere", "close-reason-NoAnswer", "close-reason-Other"],
            nodes.Where(static n => n.Attribute("id")?.StartsWith("close-reason-", StringComparison.Ordinal) == true).Select(static n => n.Attribute("id")));

        await page.RaiseAsync(
            await page.ByIdAsync("close-reason-" + reason).ConfigureAwait(true), "onchange", new ChangeEventArgs { Value = "on" }).ConfigureAwait(true);
        await SubmitFirstAsync(page).ConfigureAwait(true);

        _ = await this.Data.Deals.Received(1).CloseDealAsLostAsync(this.Data.An.Deal!.DealId, 1, reason, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        DomNode? due = await page.FindAsync(static n => n.Attribute("id") == "task-due").ConfigureAwait(true);
        Assert.Equal(offered ? "2026-04-09T09:00" : null, due?.Attribute("value"));
    }

    [Fact]
    public async Task TheLineOfSteps_MarksTheStepTheCustomerStandsOn()
    {
        DomRenderer page = await this.RecordAsync(Handler).ConfigureAwait(true);

        IReadOnlyList<DomNode> nodes = await page.NodesAsync().ConfigureAwait(true);

        Assert.Equal(
            [New.StageId.ToString(), Advise.StageId.ToString(), Quote.StageId.ToString()],
            nodes.Where(static n => n.Has("data-stage")).Select(static n => n.Attribute("data-stage")));
        Assert.Equal(New.Name, Assert.Single(nodes, static n => n.Attribute("aria-current") == "step").Text.Trim());
    }

    [Fact]
    public async Task TheAmountOfTheOpenDeal_IsShownOnlyWhenAskedFor_AndNotOnTheNextRecord()
    {
        DomRenderer page = await this.RecordAsync(Handler).ConfigureAwait(true);
        Assert.DoesNotContain("2.000.000", await TextAsync(page).ConfigureAwait(true), StringComparison.Ordinal);

        await page.ClickAsync(await page.ByIdAsync("record-show-amount").ConfigureAwait(true)).ConfigureAwait(true);
        Assert.Contains("2.000.000", await TextAsync(page).ConfigureAwait(true), StringComparison.Ordinal);

        await page.SetAsync(new() { ["ContactId"] = this.Data.Binh.ContactId }).ConfigureAwait(true);
        await page.SetAsync(new() { ["ContactId"] = this.Data.An.ContactId }).ConfigureAwait(true);

        Assert.DoesNotContain("2.000.000", await TextAsync(page).ConfigureAwait(true), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AStaleWrite_IsSaid_AndTheRecordIsReadAgain()
    {
        DomRenderer page = await this.RecordAsync(Handler).ConfigureAwait(true);
        _ = this.Data.Deals.MoveDealStageAsync(default, default, default, default).ReturnsForAnyArgs(Task.FromResult(new DealWriteOutcome(OpStatus.Stale, null)));
        this.Data.ContactDeals = [this.Data.An.Deal! with { StageId = Advise.StageId, Version = 5 }];

        await PressStepAsync(page, Quote.StageId).ConfigureAwait(true);

        Assert.Equal("Crm_Error_Stale", (await page.ByIdAsync("record-error").ConfigureAwait(true)).Text.Trim());
        Assert.Equal(Advise.StageId.ToString(), await CurrentStepAsync(page).ConfigureAwait(true));
    }

    [Fact]
    public async Task AClosedDeal_CanBeOpenedAgain_UnlessItWasMerged()
    {
        DomRenderer page = await this.RecordAsync(Handler, data => data.ContactDeals =
        [
            data.DealOf(data.An.ContactId, New.StageId, 3, DealOutcome.Lost, DealLostReason.Price),
            data.DealOf(data.An.ContactId, New.StageId, 4, DealOutcome.Lost, DealLostReason.Merged),
        ]).ConfigureAwait(true);
        _ = this.Data.Deals.ReopenDealAsync(default, default, default).ReturnsForAnyArgs(Task.FromResult(new DealWriteOutcome(OpStatus.Ok, this.Data.ContactDeals[0])));
        IReadOnlyList<DomNode> nodes = await page.NodesAsync().ConfigureAwait(true);
        await page.ClickAsync(nodes.Single(static n => n.HasClass("fold__toggle") && n.Text.Contains("Crm_ClosedDeals", StringComparison.Ordinal))).ConfigureAwait(true);
        nodes = await page.NodesAsync().ConfigureAwait(true);
        string history = nodes.Single(static n => n.Attribute("id") == "record-closed").Text;
        Assert.Contains("Crm_Reason_Price", history, StringComparison.Ordinal);
        Assert.Contains("Crm_Reason_Merged", history, StringComparison.Ordinal);

        await page.ClickAsync(Assert.Single(nodes, static n => n.HasClass("act-reopen"))).ConfigureAwait(true);

        _ = await this.Data.Deals.Received(1).ReopenDealAsync(this.Data.ContactDeals[0].DealId, 3, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task ACustomerWithNoDeal_CanBeTakenIntoCare()
    {
        DomRenderer page = await this.RecordAsync(Handler, static data => data.ContactDeals = []).ConfigureAwait(true);
        _ = this.Data.Deals.OpenDealAsync(default, default, default).ReturnsForAnyArgs(Task.FromResult(new DealWriteOutcome(OpStatus.Ok, this.Data.An.Deal)));

        await page.ClickAsync(await page.ByIdAsync("record-start").ConfigureAwait(true)).ConfigureAwait(true);

        _ = await this.Data.Deals.Received(1).OpenDealAsync(this.Data.An.ContactId, this.Data.An.FollowUp!.ConversationId, Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task ANewTask_IsSetOnTheConversation_WithWhatWasChosen()
    {
        DomRenderer page = await this.RecordAsync(Handler, static data => data.OpenTask = null).ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("record-task-new").ConfigureAwait(true)).ConfigureAwait(true);
        Assert.Equal("2026-03-11T09:00", (await page.ByIdAsync("task-due").ConfigureAwait(true)).Attribute("value"));
        await page.RaiseAsync(await page.ByIdAsync("task-kind-Meet").ConfigureAwait(true), "onchange", new ChangeEventArgs { Value = "on" }).ConfigureAwait(true);
        await TypeAsync(page, "task-note", " mang hợp đồng ").ConfigureAwait(true);

        await page.RaiseAsync(await page.ByIdAsync("task-due").ConfigureAwait(true), "onchange", new ChangeEventArgs { Value = "2026-03-10T11:00" }).ConfigureAwait(true);
        await SubmitFirstAsync(page).ConfigureAwait(true);
        Assert.Equal("Crm_Error_Due", (await page.ByIdAsync("task-due-error").ConfigureAwait(true)).Text.Trim());
        _ = await this.Data.FollowUps.DidNotReceiveWithAnyArgs().SetFollowUpAsync(default, default!, default).ConfigureAwait(true);

        await page.RaiseAsync(await page.ByIdAsync("task-due").ConfigureAwait(true), "onchange", new ChangeEventArgs { Value = "2026-03-12T15:30" }).ConfigureAwait(true);
        await SubmitFirstAsync(page).ConfigureAwait(true);

        long due = new DateTimeOffset(2026, 3, 12, 15, 30, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        Guid conversation = this.Data.An.Deal is null ? Guid.Empty : await this.ConversationAsync().ConfigureAwait(true);
        _ = await this.Data.FollowUps.Received(1).SetFollowUpAsync(
            conversation, new FollowUpDraft(FollowUpKind.Meet, "mang hợp đồng", due), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal(["Toast_TaskSaved"], this.Toasts);
    }

    // A customer added by hand has no conversation: their task is moved by naming the customer.
    [Fact]
    public async Task TheOpenTaskOfACustomerWithoutAConversation_IsMovedByNamingTheCustomer()
    {
        DomRenderer page = await this.RecordAsync(Handler, static data =>
        {
            data.OpenTask = data.An.FollowUp! with { ConversationId = Guid.Empty };
            _ = data.FollowUps.SetContactFollowUpAsync(default, default!, default)
                .ReturnsForAnyArgs(Task.FromResult(new FollowUpOutcome(OpStatus.Ok, data.OpenTask)));
        }).ConfigureAwait(true);
        FollowUpSnapshot task = this.Data.An.FollowUp!;

        await page.ClickAsync(await page.ByIdAsync("record-task-move").ConfigureAwait(true)).ConfigureAwait(true);
        await SubmitFirstAsync(page).ConfigureAwait(true);

        _ = await this.Data.FollowUps.Received(1).SetContactFollowUpAsync(
            this.Data.An.ContactId,
            new FollowUpDraft(task.Kind, task.Note, new DateTimeOffset(2026, 3, 11, 9, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds(), task.MemberId),
            Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await this.Data.FollowUps.DidNotReceiveWithAnyArgs().SetFollowUpAsync(default, default!, default).ConfigureAwait(true);
        Assert.Equal(["Toast_TaskSaved"], this.Toasts);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task OnlyWhoMayAssignAndReadMembers_CanGiveATaskToAColleague(bool assign, bool members)
    {
        string[] granted =
        [
            .. Handler,
            .. assign ? [AdminPermissions.ConversationAssign] : Array.Empty<string>(),
            .. members ? [AdminPermissions.MemberRead] : Array.Empty<string>(),
        ];
        DomRenderer page = await this.RecordAsync(granted, static data => data.OpenTask = null).ConfigureAwait(true);

        await page.ClickAsync(await page.ByIdAsync("record-task-new").ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Equal(assign && members, await page.FindAsync(static n => n.Attribute("id") == "task-member").ConfigureAwait(true) is not null);
    }

    [Fact]
    public async Task TheOpenTask_CanBeFinished_Moved_OrCancelled()
    {
        DomRenderer page = await this.RecordAsync(Handler).ConfigureAwait(true);
        FollowUpSnapshot task = this.Data.An.FollowUp!;

        await page.ClickAsync(await page.ByIdAsync("record-task-move").ConfigureAwait(true)).ConfigureAwait(true);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "task-note").ConfigureAwait(true));
        await SubmitFirstAsync(page).ConfigureAwait(true);
        _ = await this.Data.FollowUps.Received(1).SetFollowUpAsync(
            task.ConversationId,
            new FollowUpDraft(task.Kind, task.Note, new DateTimeOffset(2026, 3, 11, 9, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds(), task.MemberId),
            Arg.Any<CancellationToken>()).ConfigureAwait(true);

        await page.ClickAsync(await page.ByIdAsync("record-task-cancel").ConfigureAwait(true)).ConfigureAwait(true);
        _ = await this.Data.FollowUps.Received(1).CancelFollowUpAsync(task.FollowUpId, task.Version, Arg.Any<CancellationToken>()).ConfigureAwait(true);

        this.Data.OpenTask = task;
        await page.Dispatcher.InvokeAsync(() => this.Data.PushTask!(new FollowUpChange(this.Data.An.ContactId, task))).ConfigureAwait(true);
        this.Data.OpenTask = null;
        this.Data.FinishedTasks = [CrmData.FinishedTask(this.Data.An.ContactId, this.Data.Now, "đã gọi xong")];
        await page.ClickAsync(await page.ByIdAsync("record-task-done").ConfigureAwait(true)).ConfigureAwait(true);

        _ = await this.Data.FollowUps.Received(1).FinishFollowUpAsync(task.FollowUpId, task.Version, null, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Contains("đã gọi xong", (await page.ByIdAsync("record-history").ConfigureAwait(true)).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PushesAboutThisCustomer_AreShown_AndOthersAreNot()
    {
        DomRenderer page = await this.RecordAsync(Handler).ConfigureAwait(true);
        Guid stranger = Guid.CreateVersion7();

        await page.Dispatcher.InvokeAsync(() => this.Data.PushDeal!(this.Data.DealOf(stranger, Quote.StageId, 9))).ConfigureAwait(true);
        await page.Dispatcher.InvokeAsync(() => this.Data.PushContact!(new ChannelContactSnapshot(stranger, "Người lạ", "0999999999"))).ConfigureAwait(true);
        await page.Dispatcher.InvokeAsync(() => this.Data.PushTask!(new FollowUpChange(stranger, null))).ConfigureAwait(true);

        Assert.Equal(New.StageId.ToString(), await CurrentStepAsync(page).ConfigureAwait(true));
        Assert.DoesNotContain("Người lạ", await TextAsync(page).ConfigureAwait(true), StringComparison.Ordinal);
        _ = await page.ByIdAsync("record-task").ConfigureAwait(true);

        // A task that goes has the record read again, so the server holds what was pushed.
        this.Data.ContactDeals = [this.Data.An.Deal! with { StageId = Advise.StageId, Version = 2 }];
        this.Data.Contact = new ChannelContactSnapshot(this.Data.An.ContactId, "Chị An", CrmData.Phone);
        this.Data.OpenTask = null;
        await page.Dispatcher.InvokeAsync(() => this.Data.PushDeal!(this.Data.An.Deal! with { StageId = Advise.StageId, Version = 2 })).ConfigureAwait(true);
        await page.Dispatcher.InvokeAsync(() => this.Data.PushContact!(new ChannelContactSnapshot(this.Data.An.ContactId, "Chị An", CrmData.Phone))).ConfigureAwait(true);
        await page.Dispatcher.InvokeAsync(() => this.Data.PushTask!(new FollowUpChange(this.Data.An.ContactId, null))).ConfigureAwait(true);
        await page.Dispatcher.InvokeAsync(() => this.Data.Stages.Change(New, Advise with { Name = "Đang tư vấn" }, Quote)).ConfigureAwait(true);

        Assert.Equal(Advise.StageId.ToString(), await CurrentStepAsync(page).ConfigureAwait(true));
        Assert.Contains("Đang tư vấn", (await page.ByIdAsync("record-steps").ConfigureAwait(true)).Text, StringComparison.Ordinal);
        Assert.Equal("Chị An", (await page.ByIdAsync("record-name").ConfigureAwait(true)).Text.Trim());
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "record-task").ConfigureAwait(true));
    }

    [Fact]
    public async Task ACustomerTheServerRefuses_ShowsNothingOfThem()
    {
        DomRenderer page = await this.RecordAsync(Reader, static data => _ = data.Contacts.GetChannelContactAsync(default, default)
            .ReturnsForAnyArgs(Task.FromResult(new GetChannelContactOutcome(OpStatus.NotFound, null)))).ConfigureAwait(true);

        Assert.Null(await page.FindAsync(static n => n.Attribute("id") is "record-name" or "record-phone").ConfigureAwait(true));
        Assert.Contains("Error_NotFound", await TextAsync(page).ConfigureAwait(true), StringComparison.Ordinal);
    }

    [Fact]
    public async Task LosingTheReadRight_DropsTheRecord_AndLeavingEndsTheSubscriptions()
    {
        DomRenderer page = await this.RecordAsync(Reader).ConfigureAwait(true);

        await page.Dispatcher.InvokeAsync(() => this.Data.PushPermissions!([])).ConfigureAwait(true);

        Assert.DoesNotContain("Khách An", await TextAsync(page).ConfigureAwait(true), StringComparison.Ordinal);
        await page.DisposeAsync().ConfigureAwait(true);
        this.Data.DealSubscription.Received(1).Dispose();
        this.Data.TaskSubscription.Received(1).Dispose();
    }

    [Fact]
    public async Task ANumberShownForOneCustomer_IsMaskedOnTheNext()
    {
        DomRenderer page = await this.RecordAsync(Reader).ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("record-show-phone").ConfigureAwait(true)).ConfigureAwait(true);
        this.Data.Contact = new ChannelContactSnapshot(this.Data.Binh.ContactId, "Khách Bình", CrmData.Phone);

        await page.SetAsync(new() { ["ContactId"] = this.Data.Binh.ContactId }).ConfigureAwait(true);

        Assert.Equal("Khách Bình", (await page.ByIdAsync("record-name").ConfigureAwait(true)).Text.Trim());
        Assert.Equal("09•• ••• 123", (await page.ByIdAsync("record-phone").ConfigureAwait(true)).Text.Trim());
    }

    [Fact]
    public async Task AnOlderDeal_NeverLandsOverANewerOne()
    {
        DomRenderer page = await this.RecordAsync(Handler).ConfigureAwait(true);
        DealSnapshot deal = this.Data.An.Deal!;

        await page.Dispatcher.InvokeAsync(() => this.Data.PushDeal!(deal with { StageId = Quote.StageId, Version = 5 })).ConfigureAwait(true);
        await page.Dispatcher.InvokeAsync(() => this.Data.PushDeal!(deal with { StageId = Advise.StageId, Version = 2 })).ConfigureAwait(true);

        Assert.Equal(Quote.StageId.ToString(), await CurrentStepAsync(page).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ATaskFinishedOrChangedWhileItIsBeingMoved_IsNotSavedOver(bool finished)
    {
        DomRenderer page = await this.RecordAsync(Handler).ConfigureAwait(true);
        FollowUpSnapshot task = this.Data.An.FollowUp!;
        await page.ClickAsync(await page.ByIdAsync("record-task-move").ConfigureAwait(true)).ConfigureAwait(true);

        this.Data.OpenTask = finished ? null : task with { Note = "đồng nghiệp đã đổi", Version = task.Version + 1 };
        await page.Dispatcher.InvokeAsync(() => this.Data.PushTask!(new FollowUpChange(this.Data.An.ContactId, this.Data.OpenTask))).ConfigureAwait(true);
        await SubmitFirstAsync(page).ConfigureAwait(true);

        _ = await this.Data.FollowUps.DidNotReceiveWithAnyArgs().SetFollowUpAsync(default, default!, default).ConfigureAwait(true);
        Assert.Contains("Crm_Error_Stale", await TextAsync(page).ConfigureAwait(true), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADealClosedElsewhereWhileItIsEdited_LeavesNoFormBehind()
    {
        DomRenderer page = await this.RecordAsync(Handler).ConfigureAwait(true);
        DealSnapshot deal = this.Data.An.Deal!;
        _ = this.Data.Deals.UpdateDealAsync(default, default, default!, default, default).ReturnsForAnyArgs(
            Task.FromResult(new DealWriteOutcome(OpStatus.Stale, null)));
        await page.ClickAsync(await page.ByIdAsync("record-edit").ConfigureAwait(true)).ConfigureAwait(true);
        this.Data.ContactDeals = [deal with { Outcome = DealOutcome.Won, ClosedAtUnixMs = this.Data.Now, Version = deal.Version + 1 }];

        await SubmitAsync(page, "record-need-form").ConfigureAwait(true);

        Assert.Equal(
            "customer-record|False",
            this.Js.Calls.Last(static c => c.Identifier == "nxUpdate.setBusy" && c.Arguments.StartsWith("customer-record|", StringComparison.Ordinal)).Arguments);
    }

    [Fact]
    public async Task AnAmount_IsShownOnlyInAFormOrAnOpenedHistoryEntry()
    {
        DomRenderer page = await this.RecordAsync(Handler, data => data.ContactDeals =
        [
            data.An.Deal!,
            data.DealOf(data.An.ContactId, New.StageId, 3, DealOutcome.Lost, DealLostReason.Price) with { Amount = 750_000 },
        ]).ConfigureAwait(true);
        Assert.DoesNotContain("000\u00A0₫", await TextAsync(page).ConfigureAwait(true), StringComparison.Ordinal);

        await page.ClickAsync((await page.FindAsync(static n => n.HasClass("act-amount")).ConfigureAwait(true))!).ConfigureAwait(true);
        Assert.Contains("750.000\u00A0₫", await TextAsync(page).ConfigureAwait(true), StringComparison.Ordinal);
        await page.ClickAsync((await page.FindAsync(static n => n.HasClass("act-amount")).ConfigureAwait(true))!).ConfigureAwait(true);
        Assert.DoesNotContain("750.000", await TextAsync(page).ConfigureAwait(true), StringComparison.Ordinal);

        await page.ClickAsync(await page.ByIdAsync("record-edit").ConfigureAwait(true)).ConfigureAwait(true);
        Assert.Equal("2000000", (await page.ByIdAsync("record-amount").ConfigureAwait(true)).Attribute("value")?.Replace(".", string.Empty, StringComparison.Ordinal));
    }

    private static async Task<string?> CurrentStepAsync(DomRenderer page)
        => (await page.FindAsync(static n => n.Attribute("aria-current") == "step").ConfigureAwait(false))?.Attribute("data-stage");

    private static async Task PressStepAsync(DomRenderer page, Guid stage)
        => await page.ClickAsync((await page.FindAsync(n => n.Attribute("data-stage") == stage.ToString()).ConfigureAwait(false))!).ConfigureAwait(false);

    private static async Task<string> TextAsync(DomRenderer page) => (await page.NodesAsync().ConfigureAwait(false))[0].Text;

    private static async Task TypeAsync(DomRenderer page, string id, string text)
    {
        DomNode input = await page.ByIdAsync(id).ConfigureAwait(false);
        await page.RaiseAsync(input, "onchange", new ChangeEventArgs { Value = text }).ConfigureAwait(false);
    }

    private static async Task SubmitAsync(DomRenderer page, string form)
        => await page.RaiseAsync(await page.ByIdAsync(form).ConfigureAwait(false), "onsubmit", EventArgs.Empty).ConfigureAwait(false);

    private static async Task SubmitFirstAsync(DomRenderer page)
        => await page.RaiseAsync((await page.FindAsync(static n => n.Tag == "form").ConfigureAwait(false))!, "onsubmit", EventArgs.Empty).ConfigureAwait(false);

    private async Task<Guid> ConversationAsync()
    {
        // With no open task the conversation is found through the customer list.
        _ = await this.Data.Customers.ReceivedWithAnyArgs().ListCustomersAsync(default!, default, default).ConfigureAwait(false);
        return this.Data.An.ConversationId;
    }

    private async Task<DomRenderer> RecordAsync(string[] permissions, Action<CrmData>? arrange = null, Func<object?>? after = null)
    {
        await this.SignInAsync(permissions, "customers", arrange).ConfigureAwait(true);
        _ = after?.Invoke();
        this.Navigation.Go($"customers/{this.Data.An.ContactId}");
        return await this.RenderAsync<CustomerRecord>(new() { ["ContactId"] = this.Data.An.ContactId }).ConfigureAwait(true);
    }
}
