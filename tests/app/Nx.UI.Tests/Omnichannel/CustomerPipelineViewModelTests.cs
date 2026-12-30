// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Contracts.Omnichannel.FollowUps;
using NSubstitute;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Customers;
using Nx.UI.ViewModels.Workspace.Omnichannel;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

// Several pipelines: the chooser, the closing columns, reopening, moving between pipelines and the member's own.
public sealed partial class CustomerListViewModelTests
{
    private static readonly Guid s_warranty = Guid.Parse("01930000-0000-7000-8000-00000000d102");
    private static readonly Guid s_received = Guid.Parse("01930000-0000-7000-8000-00000000d201");
    private static readonly Guid s_repairing = Guid.Parse("01930000-0000-7000-8000-00000000d202");

    private static readonly string[] s_owner =
        [OmnichannelPermissions.Read, OmnichannelPermissions.Handle, OmnichannelPermissions.OwnPipeline];

    private static CustomerPipeline Warranty(Guid owner = default, bool canUse = true, bool archived = false)
        => new(
            s_warranty, "Bảo hành", 1, archived, owner, false, canUse,
            [new(s_received, "Tiếp nhận", 0xFF3B82F6, 0, false), new(s_repairing, "Đang sửa", 0xFF22C55E, 1, false)]);

    private static CustomerListEntry Closed(string name, Guid contact, DealOutcome outcome, int day, Guid dealId = default)
    {
        CustomerListEntry entry = Entry(name, contact);
        CustomerDeal deal = entry.Deal! with
        {
            DealId = dealId == Guid.Empty ? Guid.CreateVersion7() : dealId,
            Outcome = outcome,
            LostReason = outcome == DealOutcome.Lost ? DealLostReason.Price : DealLostReason.None,
            ClosedAtUtc = s_now.AddDays(-day),
        };
        return entry with { Deal = deal };
    }

    // A pipeline somebody made while the app was open: the push says that something changed.
    private void Ship(CustomerPipeline pipeline)
    {
        this._care.Others.Add(pipeline);
        this._care.PushPipelines();
    }

    private static CustomerClosedColumnViewModel Won(WorkspaceViewModel vm)
        => vm.Customers.BoardColumns.OfType<CustomerClosedColumnViewModel>().Single(static c => c.Outcome == DealOutcome.Won);

    private static CustomerClosedColumnViewModel Lost(WorkspaceViewModel vm)
        => vm.Customers.BoardColumns.OfType<CustomerClosedColumnViewModel>().Single(static c => c.Outcome == DealOutcome.Lost);

    private static CustomerPipelineChoice Choice(WorkspaceViewModel vm, Guid pipelineId)
        => vm.Customers.Chooser.Choices.Single(c => c.PipelineId == pipelineId);

    private static CustomerClose Close(WorkspaceViewModel vm, DealOutcome outcome)
        => new(vm.Customers.Columns.SelectMany(static c => c.Rows).First(), outcome);

    [Fact]
    public Task TheChooser_IsThereForSeveralPipelines_AndEveryReadAsksTheShownOne() => this.RunAsync(async vm =>
    {
        this.Ship(Warranty());
        this.Board(("Lan", ChannelVmFixture.Contact, FakeCustomerCareClient.New));
        Enter(vm);

        Assert.True(vm.Customers.Chooser.IsVisible);
        Assert.Equal("Bán hàng", vm.Customers.Chooser.Title);
        Assert.All(this._care.Requests, r => Assert.Equal(FakeCustomerCareClient.Sales, r.Request.PipelineId));
        this._care.Requests.Clear();
        this._care.ClosedRequests.Clear();
        this._care.TotalsRequests.Clear();

        vm.Customers.ChoosePipelineCommand.Execute(Choice(vm, s_warranty));

        Assert.Equal(["Tiếp nhận", "Đang sửa"], vm.Customers.Columns.Select(static c => c.Name));
        Assert.Equal(["Tiếp nhận", "Đang sửa", "Có đơn", "Không mua"], vm.Customers.BoardColumns.Select(static c => c.Name));
        await UntilAsync(() => this._care.ClosedRequests.Count >= 2).ConfigureAwait(true);
        Assert.All(this._care.Requests, r => Assert.Equal(s_warranty, r.Request.PipelineId));
        Assert.All(this._care.ClosedRequests, r => Assert.Equal(s_warranty, r.Request.PipelineId));
        Assert.Contains(this._care.TotalsRequests, static r => r.PipelineId == s_warranty);

        // A change of width is no choice.
        vm.Navigation.IsCompactLayout = true;
        vm.Navigation.IsCompactLayout = false;
        Assert.Equal("Bảo hành", vm.Customers.Chooser.Title);
    });

    [Fact]
    public Task OnePipeline_HasNoChooser_AndAsksAsBefore() => this.RunAsync(async vm =>
    {
        this.Board(("Lan", ChannelVmFixture.Contact, FakeCustomerCareClient.New));
        Enter(vm);

        Assert.False(vm.Customers.Chooser.IsVisible);
        Assert.All(this._care.Requests, static r => Assert.Equal(Guid.Empty, r.Request.PipelineId));
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task TheChooser_LeadsToTheMembersOwnPipelines_ForWhoMayMakeThem() => this.RunAsync(
        async vm =>
        {
            Enter(vm);

            Assert.True(vm.Customers.Chooser.IsVisible);
            Assert.True(vm.Customers.Chooser.OffersMine);
            await Task.CompletedTask.ConfigureAwait(true);
        },
        s_owner);

    [Fact]
    public Task APipelineOnlyLookedAt_IsUnderItsHeading_AndCannotBeATarget() => this.RunAsync(async vm =>
    {
        this.Ship(Warranty(canUse: false));
        this.Board(("Lan", ChannelVmFixture.Contact, FakeCustomerCareClient.New));
        Enter(vm);

        Assert.Equal("Chỉ xem", Choice(vm, s_warranty).GroupText);
        Assert.Empty(vm.Customers.PipelineTargets(vm.Customers.Columns[0].Rows[0]));
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task TheQuietLine_CountsTheOtherPipelines_AndLeadsToTheListOfAll() => this.RunAsync(async vm =>
    {
        this.Ship(Warranty());
        this.Board(("Lan", ChannelVmFixture.Contact, FakeCustomerCareClient.New));
        this._care.Totals = new(OpStatus.Ok, 5, 0, 0, 0, []);
        this._care.PipelineTotals[FakeCustomerCareClient.Sales] = new(OpStatus.Ok, 2, 0, 0, 0, [new(FakeCustomerCareClient.New, 2, 0)]);
        Enter(vm);

        Assert.True(vm.Customers.OffersEveryPipeline);
        Assert.Equal(this._loc.Format("CustomerElsewhereFormat", 3), vm.Customers.NoStepText);

        vm.Customers.ShowQuietLineCommand.Execute(null);

        Assert.True(vm.Customers.IsList);
        Assert.Equal(Guid.Empty, this._care.Requests[^1].Request.PipelineId);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task ARememberedPipeline_IsShown_AndAnArchivedOneFallsBackToTheDefault() => this.RunAsync(async vm =>
    {
        this.Ship(Warranty());
        vm.ApplyPreferences(new UserPreferences
        {
            CustomerPipelineChoices = new Dictionary<string, Guid> { [vm.Account.ScopeKey] = s_warranty },
            CustomerListOnePipelineChoices = new Dictionary<string, bool> { [vm.Account.ScopeKey] = true },
        });
        this.Board(("Lan", ChannelVmFixture.Contact, s_received));
        Enter(vm);
        Assert.Equal("Bảo hành", vm.Customers.Chooser.Title);

        this._care.Others[0] = Warranty(archived: true);
        this._care.PushPipelines();
        await UntilAsync(() => vm.Customers.Columns.Select(static c => c.Name).FirstOrDefault() == "Mới").ConfigureAwait(true);
    });

    [Fact]
    public Task Closing_SendsNothingBeforeItIsConfirmed_AndCancellingLeavesTheCard() => this.RunAsync(async vm =>
    {
        this.Board(("Lan", ChannelVmFixture.Contact, FakeCustomerCareClient.New));
        Enter(vm);

        vm.Customers.CloseCardCommand.Execute(Close(vm, DealOutcome.Won));

        Assert.True(vm.Customers.Closing.IsOpen);
        Assert.True(vm.Customers.Closing.IsWinning);
        Assert.DoesNotContain(this._care.Calls, static c => c.StartsWith("win", StringComparison.Ordinal));

        vm.Customers.Closing.CancelCommand.Execute(null);

        Assert.False(vm.Customers.Closing.IsOpen);
        _ = Assert.Single(vm.Customers.Columns[0].Rows);
        Assert.DoesNotContain(this._care.Calls, static c => c.StartsWith("win", StringComparison.Ordinal));
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task AConfirmedWin_SendsTheAmount_AndTakesTheCardOff() => this.RunAsync(async vm =>
    {
        this.Board(("Lan", ChannelVmFixture.Contact, FakeCustomerCareClient.New));
        Enter(vm);
        vm.Customers.CloseCardCommand.Execute(Close(vm, DealOutcome.Won));
        vm.Customers.Closing.AmountInput = "5000000";

        await vm.Customers.Closing.ConfirmWonCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Contains("win 1 5000000", this._care.Calls);
        Assert.False(vm.Customers.Closing.IsOpen);
        Assert.Empty(vm.Customers.Columns[0].Rows);
    });

    [Fact]
    public Task ARefusedWin_KeepsTheCard_WithAWord() => this.RunAsync(async vm =>
    {
        this.Board(("Lan", ChannelVmFixture.Contact, FakeCustomerCareClient.New));
        Enter(vm);
        this._care.Refusal = OpStatus.Forbidden;
        vm.Customers.CloseCardCommand.Execute(Close(vm, DealOutcome.Won));
        vm.Customers.Closing.AmountInput = "5000000";

        await vm.Customers.Closing.ConfirmWonCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.False(vm.Customers.Closing.IsOpen);
        _ = Assert.Single(vm.Customers.Columns[0].Rows);
        Assert.Equal("Lan: " + this._loc.Get("CareForbidden"), vm.Customers.Notice);
    });

    [Fact]
    public Task AColleaguesChange_ClosesTheClosingDialog() => this.RunAsync(async vm =>
    {
        this.Board(("Lan", ChannelVmFixture.Contact, FakeCustomerCareClient.New));
        Enter(vm);
        vm.Customers.CloseCardCommand.Execute(Close(vm, DealOutcome.Lost));

        this._care.PushDeal(Deal(ChannelVmFixture.Contact, amount: 1, version: 2));

        Assert.False(vm.Customers.Closing.IsOpen);
        Assert.Equal("Lan: " + this._loc.Get("CareStale"), vm.Customers.Notice);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task NotNow_OffersTheReminderOfTheCareCard_ThirtyDaysAhead() => this.RunAsync(async vm =>
    {
        this.Board(("Lan", ChannelVmFixture.Contact, FakeCustomerCareClient.New));
        Enter(vm);
        vm.Customers.CloseCardCommand.Execute(Close(vm, DealOutcome.Lost));
        CustomerChoice notNow = vm.Customers.Closing.Reasons.Single(static r => r.Value is DealLostReason.NotNow);

        await vm.Customers.Closing.LoseCommand.ExecuteAsync(notNow).ConfigureAwait(true);

        Assert.True(vm.Customers.Closing.IsReminding);
        Assert.True(vm.Customers.Closing.TaskForm.IsOpen);
        Assert.Contains("lose 1 NotNow", this._care.Calls);

        await vm.Customers.Closing.TaskForm.SaveOwnCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.False(vm.Customers.Closing.IsOpen);
        Assert.InRange((this._care.Draft!.DueAtUtc - s_now).TotalDays, 29, 31);
    });

    [Fact]
    public Task LosingTheRightToHandle_ClosesTheDialog() => this.RunAsync(async vm =>
    {
        this.Board(("Lan", ChannelVmFixture.Contact, FakeCustomerCareClient.New));
        Enter(vm);
        vm.Customers.CloseCardCommand.Execute(Close(vm, DealOutcome.Won));

        _ = this._session.OmnichannelPermissions.Returns(OmnichannelPermissionSet.Create([OmnichannelPermissions.Read]));
        this._session.OmnichannelPermissionsChanged += Raise.Event<Action<OmnichannelPermissionSet>>(
            OmnichannelPermissionSet.Create([OmnichannelPermissions.Read]));

        Assert.False(vm.Customers.Closing.IsOpen);
        Assert.False(vm.Customers.CanMove);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task TheClosingColumns_HoldOneCardPerDeal_AndTheTotalsCountThem() => this.RunAsync(async vm =>
    {
        this.Board(("Lan", ChannelVmFixture.Contact, FakeCustomerCareClient.New));
        this._care.Won.Add(Closed("Lan", ChannelVmFixture.Contact, DealOutcome.Won, day: 1));
        this._care.Won.Add(Closed("Lan", ChannelVmFixture.Contact, DealOutcome.Won, day: 9));
        this._care.Lost.Add(Closed("Minh", s_minh, DealOutcome.Lost, day: 2));
        this._care.Totals = new(OpStatus.Ok, 1, 0, 0, 0, [new(FakeCustomerCareClient.New, 1, 0)], 2, 1);
        Enter(vm);
        await UntilAsync(() => Won(vm).Cards.Count == 2).ConfigureAwait(true);

        Assert.Equal(("2", "1"), (Won(vm).CountText, Lost(vm).CountText));
        Assert.Contains(this._loc.Get("CareReasonPrice"), Lost(vm).Cards[0].DetailText, StringComparison.Ordinal);
    });

    [Fact]
    public Task APush_NeverBuildsACard_TheColumnIsReadAgain() => this.RunAsync(async vm =>
    {
        this.Board(("Lan", ChannelVmFixture.Contact, FakeCustomerCareClient.New));
        Enter(vm);
        await UntilAsync(() => this._care.ClosedRequests.Count >= 2).ConfigureAwait(true);
        CustomerListEntry won = Closed("Hà", s_gone, DealOutcome.Won, day: 0);
        this._care.Won.Add(won);
        int reads = this._care.ClosedRequests.Count;

        this._care.PushDeal(won.Deal! with { Version = 3 });
        Assert.Empty(Won(vm).Cards);
        this._time.Advance(TimeSpan.FromSeconds(2));
        await UntilAsync(() => Won(vm).Cards.Count == 1).ConfigureAwait(true);
        Assert.True(this._care.ClosedRequests.Count > reads);
        Assert.Equal("Hà", Won(vm).Cards[0].Name);
    });

    [Fact]
    public Task APushThatOpensAHeldDeal_TakesItsCardOut() => this.RunAsync(async vm =>
    {
        CustomerListEntry won = Closed("Hà", s_gone, DealOutcome.Won, day: 1);
        this._care.Won.Add(won);
        this.Board(("Lan", ChannelVmFixture.Contact, FakeCustomerCareClient.New));
        Enter(vm);
        await UntilAsync(() => Won(vm).Cards.Count == 1).ConfigureAwait(true);

        this._care.PushDeal(won.Deal! with { Outcome = DealOutcome.Open, ClosedAtUtc = null, Version = 5 });

        Assert.Empty(Won(vm).Cards);
    });

    [Fact]
    public Task Reopening_OntoAnotherStep_IsTwoWrites_AndARefusedSecondSaysSo() => this.RunAsync(async vm =>
    {
        CustomerListEntry won = Closed("Hà", s_gone, DealOutcome.Won, day: 1);
        this._care.Won.Add(won);
        this._care.Deals.Add(won.Deal!);
        this.Board(("Lan", ChannelVmFixture.Contact, FakeCustomerCareClient.New));
        Enter(vm);
        await UntilAsync(() => Won(vm).Cards.Count == 1).ConfigureAwait(true);
        this._care.Refusals.Enqueue(OpStatus.Ok);
        this._care.Refusals.Enqueue(OpStatus.Unavailable);

        await vm.Customers.ReopenCardCommand
            .ExecuteAsync(new CustomerReopen(Won(vm).Cards[0], FakeCustomerCareClient.Quoting))
            .ConfigureAwait(true);

        Assert.Equal(["reopen 1", $"move 2 {FakeCustomerCareClient.Quoting}"], this._care.Calls.Where(static c => c.StartsWith("reopen", StringComparison.Ordinal) || c.StartsWith("move", StringComparison.Ordinal)));
        Assert.Equal("Hà: " + this._loc.Get("CustomerReopenedNotMoved"), vm.Customers.Notice);
    });

    [Fact]
    public Task Reopening_ACustomerAlreadyInCare_KeepsTheClosedCard() => this.RunAsync(async vm =>
    {
        CustomerListEntry won = Closed("Hà", s_gone, DealOutcome.Won, day: 1);
        this._care.Won.Add(won);
        this.Board(("Lan", ChannelVmFixture.Contact, FakeCustomerCareClient.New));
        Enter(vm);
        await UntilAsync(() => Won(vm).Cards.Count == 1).ConfigureAwait(true);
        this._care.Refusal = OpStatus.Conflict;
        this._care.Current = won.Deal! with { DealId = Guid.CreateVersion7(), Outcome = DealOutcome.Open, ClosedAtUtc = null };
        CustomerDealCardViewModel card = Won(vm).Cards[0];

        await vm.Customers.ReopenCardCommand.ExecuteAsync(new CustomerReopen(card, Guid.Empty)).ConfigureAwait(true);

        Assert.Same(card, Assert.Single(Won(vm).Cards));
        Assert.Equal("Hà: " + this._loc.Get("CustomerAlreadyInCare"), vm.Customers.Notice);
    });

    [Fact]
    public Task AMoveToAnotherPipeline_NamesIt() => this.RunAsync(async vm =>
    {
        this.Ship(Warranty());
        this.Board(("Lan", ChannelVmFixture.Contact, FakeCustomerCareClient.New));
        Enter(vm);
        CustomerRowViewModel lan = vm.Customers.Columns[0].Rows[0];
        CustomerPipelineTarget target = Assert.Single(vm.Customers.PipelineTargets(lan));

        await vm.Customers.MoveToCommand.ExecuteAsync(new CustomerMove(lan, target.StageId)).ConfigureAwait(true);

        Assert.Contains($"move 1 {s_received}", this._care.Calls);
        Assert.Contains("Bảo hành", vm.Customers.Notice, StringComparison.Ordinal);
        Assert.Empty(vm.Customers.Columns[0].Rows);
    });

    [Fact]
    public Task ARefusedReadOfThePipelines_SaysSo_AndRetryReadsAgain()
    {
        this._care.PipelinesStatus = OpStatus.Unavailable;
        return this.RunAsync(async vm =>
    {
        this.Board(("Lan", ChannelVmFixture.Contact, FakeCustomerCareClient.New));
        Enter(vm);

        Assert.True(vm.Customers.IsOffline);
        this._care.PipelinesStatus = OpStatus.Ok;
        await vm.Customers.RetryCommand.ExecuteAsync(null).ConfigureAwait(true);

        await UntilAsync(() => vm.Customers.Columns.Count == 2).ConfigureAwait(true);
        Assert.False(vm.Customers.IsOffline);
    });
    }

    [Fact]
    public Task AnUnknownStep_IsReadOnce_AndNotAskedAgainUntilAPush() => this.RunAsync(async vm =>
    {
        this.Board(("Lan", ChannelVmFixture.Contact, FakeCustomerCareClient.New), ("Minh", s_minh, FakeCustomerCareClient.New));
        Enter(vm);
        int reads = this._care.PipelineReads;

        this._care.PushDeal(Deal(ChannelVmFixture.Contact, version: 2) with { StageId = s_received });
        await UntilAsync(() => this._care.PipelineReads > reads).ConfigureAwait(true);
        int after = this._care.PipelineReads;
        this._care.PushDeal(Deal(s_minh, version: 3) with { StageId = s_received });
        await Task.Delay(50).ConfigureAwait(true);

        Assert.Equal(after, this._care.PipelineReads);
    });

    [Fact]
    public Task TheMembersOwnPipelines_AreMadeRenamedAndOrdered() => this.RunAsync(
        async vm =>
        {
            this.Ship(Warranty(ChannelSessionFixture.Me));
            Enter(vm);
            CustomerPipelinesViewModel mine = vm.Customers.Pipelines;
            mine.OpenCommand.Execute(null);
            Assert.Equal(["Bảo hành"], mine.Items.Select(static l => l.Name));

            mine.NewName = "Khách quen";
            await mine.AddCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal($"pipeline {Guid.Empty} Khách quen", this._care.Shapes[^1]);

            mine.EditCommand.Execute(mine.Items[0]);
            mine.NameInput = "Sửa chữa";
            await mine.RenameCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal($"pipeline {s_warranty} Sửa chữa", this._care.Shapes[^1]);

            await mine.ReorderAsync(mine.Steps[0], 1).ConfigureAwait(true);
            Assert.Equal($"order stages {s_repairing} {s_received}", this._care.Shapes[^1]);

            this._care.ShapeAnswers.Enqueue(OpStatus.Conflict);
            mine.NameInput = "Bán hàng";
            await mine.RenameCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal(this._loc.Get("PipelineNameTaken"), mine.Notice);
        },
        s_owner);

    [Fact]
    public Task ArchivingAPipelineWithCustomers_AsksWhereTheyGo_AndSaysWhenOneIsHidden() => this.RunAsync(
        async vm =>
        {
            this.Ship(Warranty(ChannelSessionFixture.Me));
            Enter(vm);
            CustomerPipelinesViewModel mine = vm.Customers.Pipelines;
            mine.OpenCommand.Execute(null);
            this._care.ShapeAnswers.Enqueue(OpStatus.Conflict);

            await mine.ArchiveCommand.ExecuteAsync(mine.Items[0]).ConfigureAwait(true);

            Assert.True(mine.IsAsking);
            Assert.Equal(FakeCustomerCareClient.New, Assert.Single(mine.TargetSteps, static s => s.IsSelected).Id);
            this._care.ShapeAnswers.Enqueue(OpStatus.Forbidden);
            await mine.ConfirmArchiveCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.False(mine.IsAsking);
            Assert.Equal(this._loc.Get("PipelineHiddenCustomer"), mine.Notice);
            Assert.Equal($"archive pipeline {s_warranty} True {FakeCustomerCareClient.New}", this._care.Shapes[^1]);
        },
        s_owner);

    [Fact]
    public Task LosingTheRightToOwn_ClosesThePageWithAWord() => this.RunAsync(
        async vm =>
        {
            Enter(vm);
            vm.Customers.Pipelines.OpenCommand.Execute(null);
            OmnichannelPermissionSet less = OmnichannelPermissionSet.Create([OmnichannelPermissions.Read, OmnichannelPermissions.Handle]);
            _ = this._session.OmnichannelPermissions.Returns(less);

            this._session.OmnichannelPermissionsChanged += Raise.Event<Action<OmnichannelPermissionSet>>(less);

            Assert.False(vm.Customers.Pipelines.IsOpen);
            Assert.Contains(this._loc.Get("CareForbidden"), vm.Customers.Notice, StringComparison.Ordinal);
            await Task.CompletedTask.ConfigureAwait(true);
        },
        s_owner);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ARowOfAListOfOnePipeline_LeavesWhenItsDealIsNoLongerOpenThere(bool closed) => this.RunAsync(async vm =>
    {
        this.Ship(Warranty());
        this.Board(("Lan", ChannelVmFixture.Contact, FakeCustomerCareClient.New));
        Enter(vm);
        _ = Assert.Single(vm.Customers.Columns[0].Rows);
        CustomerDeal deal = this._care.Customers[0].Deal!;

        this._care.PushTask(ChannelVmFixture.Contact, new CustomerTask(
            Guid.CreateVersion7(), ChannelVmFixture.Contact, Guid.Empty, FollowUpKind.Call, string.Empty, s_now.AddDays(1), 1, null));
        this._care.PushDeal(closed
            ? deal with { Outcome = DealOutcome.Won, ClosedAtUtc = s_now, Version = deal.Version + 1 }
            : deal with { StageId = s_received, Version = deal.Version + 1 });

        Assert.All(vm.Customers.Columns, static c => Assert.Empty(c.Rows));
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task ACustomerAColleagueHandsOverInAnotherPipeline_IsCountedOnTheQuietLine() => this.RunAsync(async vm =>
    {
        this.Ship(Warranty());
        this.Board(("Lan", ChannelVmFixture.Contact, FakeCustomerCareClient.New));
        this._care.Totals = new(OpStatus.Ok, 1, 0, 0, 0, []);
        this._care.PipelineTotals[FakeCustomerCareClient.Sales] = new(OpStatus.Ok, 1, 0, 0, 0, [new(FakeCustomerCareClient.New, 1, 0)]);
        Enter(vm);
        Assert.NotEqual(this._loc.Format("CustomerElsewhereFormat", 1), vm.Customers.NoStepText);

        this._care.Totals = new(OpStatus.Ok, 2, 0, 0, 0, []);
        this._care.PushDeal(Deal(s_gone, version: 1) with { StageId = s_received });
        this._time.Advance(TimeSpan.FromSeconds(2));

        await UntilAsync(() => vm.Customers.NoStepText == this._loc.Format("CustomerElsewhereFormat", 1)).ConfigureAwait(true);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task LosingTheRightToRead_KeepsNoClosedCardAndNoDialog(bool gone) => this.RunAsync(async vm =>
    {
        this.Board(("Lan", ChannelVmFixture.Contact, FakeCustomerCareClient.New));
        CustomerListEntry won = Closed("Lan", ChannelVmFixture.Contact, DealOutcome.Won, day: 1);
        this._care.Won.Add(won with { ConversationId = Room(ChannelVmFixture.Contact) });
        Enter(vm);
        await UntilAsync(() => Won(vm).Cards.Count == 1).ConfigureAwait(true);
        vm.Customers.CloseCardCommand.Execute(Close(vm, DealOutcome.Won));
        this._care.Won.Clear();
        CustomerClosedColumnViewModel column = Won(vm);

        if (gone)
        {
            this._session.OmnichannelConversationGone += Raise.Event<Action<Guid>>(Room(ChannelVmFixture.Contact));
        }
        else
        {
            _ = this._session.OmnichannelPermissions.Returns(OmnichannelPermissionSet.Empty);
            this._session.OmnichannelPermissionsChanged += Raise.Event<Action<OmnichannelPermissionSet>>(OmnichannelPermissionSet.Empty);
        }

        await UntilAsync(() => column.Cards.Count == 0 && !vm.Customers.Closing.IsOpen).ConfigureAwait(true);
    });

    [Fact]
    public Task AReader_SeesTheChooserAndTheClosingColumns_AndChangesNothing() => this.RunAsync(
        async vm =>
        {
            this.Ship(Warranty(canUse: false));
            this.Board(("Lan", ChannelVmFixture.Contact, FakeCustomerCareClient.New));
            this._care.Won.Add(Closed("Lan", ChannelVmFixture.Contact, DealOutcome.Won, day: 1));
            Enter(vm);
            await UntilAsync(() => Won(vm).Cards.Count == 1).ConfigureAwait(true);

            Assert.True(vm.Customers.Chooser.IsVisible);
            Assert.False(vm.Customers.CanMove);
            Assert.All(vm.Customers.Chooser.Choices, static c => Assert.DoesNotContain("Chỉ xem", c.GroupText, StringComparison.Ordinal));
            vm.Customers.CloseCardCommand.Execute(Close(vm, DealOutcome.Won));
            Assert.False(vm.Customers.Closing.IsOpen);
        },
        [OmnichannelPermissions.Read]);

    [Fact]
    public Task TheLimitsAreSaidBeforeAnythingIsSent() => this.RunAsync(
        async vm =>
        {
            for (int i = 0; i < 5; i++)
            {
                this.Ship(Warranty(ChannelSessionFixture.Me) with
                {
                    PipelineId = Guid.CreateVersion7(),
                    Name = $"Riêng {i}",
                    Stages = [.. Enumerable.Range(0, 8).Select(static s => new CustomerDealStage(Guid.CreateVersion7(), $"Bước {s}", 0xFF3B82F6, s, false))],
                });
            }

            Enter(vm);
            CustomerPipelinesViewModel mine = vm.Customers.Pipelines;
            mine.OpenCommand.Execute(null);

            mine.NewName = "Thứ sáu";
            await mine.AddCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal(this._loc.Get("PipelineOwnLimit"), mine.Notice);

            mine.EditCommand.Execute(mine.Items[0]);
            mine.NewStepName = "Thứ chín";
            await mine.AddStepCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal(this._loc.Get("PipelineStepLimit"), mine.Notice);
            Assert.Empty(this._care.Shapes);
        },
        s_owner);

    [Theory]
    [InlineData(false, "PipelineTargetGone")]
    [InlineData(true, "CareForbidden")]
    public Task AfterAForbiddenArchive_ALostRightAndAnUnusableTargetHaveTheirOwnWords(bool rightGone, string word) => this.RunAsync(
        async vm =>
        {
            CustomerPipeline other = Warranty(ChannelSessionFixture.Me) with
            {
                PipelineId = Guid.CreateVersion7(),
                Name = "Đích",
                SortOrder = 2,
                Stages = [new(Guid.CreateVersion7(), "Bước đích", 0xFF3B82F6, 0, false)],
            };
            this.Ship(Warranty(ChannelSessionFixture.Me));
            this.Ship(other);
            Enter(vm);
            CustomerPipelinesViewModel mine = vm.Customers.Pipelines;
            mine.OpenCommand.Execute(null);
            this._care.ShapeAnswers.Enqueue(OpStatus.Conflict);
            await mine.ArchiveCommand.ExecuteAsync(mine.Items[0]).ConfigureAwait(true);
            mine.ChooseTargetPipelineCommand.Execute(mine.TargetPipelines.Single(p => p.Id == other.PipelineId));

            this._care.ShapeAnswers.Enqueue(OpStatus.Forbidden);
            this._care.OnShape = () =>
            {
                if (rightGone)
                {
                    OmnichannelPermissionSet less = OmnichannelPermissionSet.Create([OmnichannelPermissions.Read, OmnichannelPermissions.Handle]);
                    _ = this._session.OmnichannelPermissions.Returns(less);
                    this._session.OmnichannelPermissionsChanged += Raise.Event<Action<OmnichannelPermissionSet>>(less);
                }
                else
                {
                    this._care.Others[^1] = other with { CanUse = false };
                }
            };
            await mine.ConfirmArchiveCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(this._loc.Get(word), rightGone ? vm.Customers.Notice : mine.Notice);
        },
        s_owner);

    [Fact]
    public Task ARestoredNameThatIsTaken_IsSaidSo() => this.RunAsync(
        async vm =>
        {
            this.Ship(Warranty(ChannelSessionFixture.Me, archived: true));
            Enter(vm);
            CustomerPipelinesViewModel mine = vm.Customers.Pipelines;
            mine.OpenCommand.Execute(null);
            this._care.ShapeAnswers.Enqueue(OpStatus.Conflict);

            await mine.RestoreCommand.ExecuteAsync(mine.Items[0]).ConfigureAwait(true);

            Assert.Equal($"archive pipeline {s_warranty} False {Guid.Empty}", this._care.Shapes[^1]);
            Assert.Equal(this._loc.Get("PipelineNameTaken"), mine.Notice);
        },
        s_owner);
}
