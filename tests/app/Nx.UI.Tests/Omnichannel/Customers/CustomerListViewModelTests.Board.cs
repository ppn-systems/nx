// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Contracts.Omnichannel.Deals;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Customers;
using Xunit;
using static Nx.UI.Tests.Fixtures.Scenes.PictureScene;

namespace Nx.UI.Tests.Omnichannel.Customers;

// The board, the number on the tab and the line beside a conversation, over the same workspace as the list.
public sealed partial class CustomerListViewModelTests
{
    [Fact]
    public Task TheBoard_IsWhatAWideLayoutOpens_AndAPhoneOpensTheList() => this.RunAsync(async vm =>
    {
        Assert.True(vm.Customers.IsBoard);
        Assert.True(vm.Customers.ShowsColumns);

        vm.Navigation.IsCompactLayout = true;

        Assert.True(vm.Customers.IsList);
        Assert.False(vm.Customers.ShowsColumns);

        vm.Customers.ShowBoardCommand.Execute(null);

        Assert.True(vm.Customers.ShowsOneStep);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task TheColumns_AreTheActiveStepsInOrder_EachWithItsOwnCards() => this.RunAsync(async vm =>
    {
        this.Board(("Lan", ChannelVmFixture.Contact, FakeCustomerCareClient.Quoting), ("Minh", s_minh, FakeCustomerCareClient.New));
        this._care.Stages.Add(new(Guid.NewGuid(), "Cũ", 0, 2, IsArchived: true));

        Enter(vm);

        Assert.Equal(["Mới", "Báo giá"], vm.Customers.Columns.Select(static c => c.Name));
        Assert.Equal([["Minh"], ["Lan"]], vm.Customers.Columns.Select(static c => c.Rows.Select(static r => r.Name).ToArray()));
        Assert.Equal("Mới: 2 khách", vm.Customers.Columns[0].AccessibleName);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task AStepFilter_LeavesItsColumnAlone() => this.RunAsync(async vm =>
    {
        this.Board(("Lan", ChannelVmFixture.Contact, FakeCustomerCareClient.Quoting), ("Minh", s_minh, FakeCustomerCareClient.New));
        Enter(vm);

        vm.Customers.ChooseStepCommand.Execute(vm.Customers.Steps.Single(s => s.StageId == FakeCustomerCareClient.Quoting));

        Assert.Equal(["Báo giá"], vm.Customers.Columns.Select(static c => c.Name));
        Assert.Equal(["Lan"], vm.Customers.Columns[0].Rows.Select(static r => r.Name));
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task EachColumn_PagesByItself() => this.RunAsync(async vm =>
    {
        CustomerListEntry first = OnStep("A", Guid.NewGuid(), FakeCustomerCareClient.New);
        CustomerListEntry second = OnStep("B", Guid.NewGuid(), FakeCustomerCareClient.New);
        this._care.Page = (request, after) => request.StageId != FakeCustomerCareClient.New
            ? new(OpStatus.Ok, [], null)
            : after is null ? new(OpStatus.Ok, [first], first.Key) : new(OpStatus.Ok, [second], null);
        this._care.Totals = new(OpStatus.Ok, 2, 0, 0, 0, []);
        Enter(vm);
        await UntilAsync(() => vm.Customers.Columns[0].Rows.Count == 2).ConfigureAwait(true);

        (CustomerListRequest request, CustomerListKey? from) = Assert.Single(this._care.Requests, static r => r.After is not null);
        Assert.Equal((FakeCustomerCareClient.New, first.Key), (request.StageId, from));
        Assert.Empty(vm.Customers.Columns[1].Rows);
    });

    [Fact]
    public Task AMove_ShowsAtOnce_AndStaysWhenTheServerAgrees() => this.RunAsync(async vm =>
    {
        this.Board(("Lan", ChannelVmFixture.Contact, FakeCustomerCareClient.New));
        Enter(vm);
        TaskCompletionSource hold = new();
        this._care.Hold = hold;
        CustomerRowViewModel lan = vm.Customers.Columns[0].Rows[0];

        Task move = vm.Customers.MoveToCommand.ExecuteAsync(new DealMoveRequest(lan, FakeCustomerCareClient.Quoting));

        Assert.False(move.IsCompleted);
        Assert.Same(lan, Assert.Single(vm.Customers.Columns[1].Rows));
        Assert.Empty(vm.Customers.Columns[0].Rows);

        // A read sent before the write is answered does not put the card back.
        await vm.Customers.RetryCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.Same(lan, Assert.Single(vm.Customers.Columns[1].Rows));

        hold.SetResult();
        await move.ConfigureAwait(true);

        Assert.Same(lan, Assert.Single(vm.Customers.Columns[1].Rows));
        Assert.Equal(string.Empty, vm.Customers.Notice);
    });

    [Fact]
    public Task ARefusedMove_GoesBack_WithAWord() => this.RunAsync(async vm =>
    {
        this.Board(("Lan", ChannelVmFixture.Contact, FakeCustomerCareClient.New));
        Enter(vm);
        this._care.Refusal = OpStatus.Forbidden;
        CustomerRowViewModel lan = vm.Customers.Columns[0].Rows[0];

        await vm.Customers.MoveToCommand.ExecuteAsync(new DealMoveRequest(lan, FakeCustomerCareClient.Quoting)).ConfigureAwait(true);

        Assert.Same(lan, Assert.Single(vm.Customers.Columns[0].Rows));
        Assert.Empty(vm.Customers.Columns[1].Rows);
        Assert.Equal("Lan: " + this._loc.Get("CareForbidden"), vm.Customers.Notice);
    });

    [Fact]
    public Task APushDuringAMove_IsWhatStays() => this.RunAsync(async vm =>
    {
        this.Board(("Lan", ChannelVmFixture.Contact, FakeCustomerCareClient.New));
        Enter(vm);
        TaskCompletionSource hold = new();
        this._care.Hold = hold;
        this._care.Refusal = OpStatus.Stale;
        CustomerRowViewModel lan = vm.Customers.Columns[0].Rows[0];
        Task move = vm.Customers.MoveToCommand.ExecuteAsync(new DealMoveRequest(lan, FakeCustomerCareClient.Quoting));

        // A colleague closed the deal meanwhile: the card does not come back to the step it left.
        this._care.Customers.Clear();
        this._care.PushDeal(Deal(ChannelVmFixture.Contact, outcome: DealOutcome.Lost, version: 2));
        hold.SetResult();
        await move.ConfigureAwait(true);

        Assert.All(vm.Customers.Columns, static c => Assert.Empty(c.Rows));
    });

    [Fact]
    public Task WithoutTheRightToHandle_NothingMoves() => this.RunAsync(
        async vm =>
        {
            this.Board(("Lan", ChannelVmFixture.Contact, FakeCustomerCareClient.New));
            Enter(vm);

            Assert.False(vm.Customers.CanMove);
            await vm.Customers.MoveToCommand.ExecuteAsync(new DealMoveRequest(vm.Customers.Columns[0].Rows[0], FakeCustomerCareClient.Quoting)).ConfigureAwait(true);

            _ = Assert.Single(vm.Customers.Columns[0].Rows);
            Assert.DoesNotContain(this._care.Calls, c => c.StartsWith("move", StringComparison.Ordinal));
        },
        permissions: [OmnichannelPermissions.Read]);

    [Fact]
    public Task AStepArchivedWhileShown_LosesItsColumn_AndItsCardsAreReadAgain() => this.RunAsync(async vm =>
    {
        this.Board(("Lan", ChannelVmFixture.Contact, FakeCustomerCareClient.Quoting));
        Enter(vm);
        int reads = this._care.Requests.Count;
        this._care.Customers[0] = OnStep("Lan", ChannelVmFixture.Contact, FakeCustomerCareClient.New);

        this._care.PushStages(
            new CustomerDealStage(FakeCustomerCareClient.New, "Mới", 0, 0, false),
            new CustomerDealStage(FakeCustomerCareClient.Quoting, "Báo giá", 0, 1, IsArchived: true));
        await UntilAsync(() => this._care.Requests.Count > reads).ConfigureAwait(true);

        CustomerColumnViewModel only = Assert.Single(vm.Customers.Columns);
        Assert.Equal(["Lan"], only.Rows.Select(static r => r.Name));
    });

    [Fact]
    public Task CustomersOnNoStep_AreCountedInOneLine() => this.RunAsync(async vm =>
    {
        this.Board(("Lan", ChannelVmFixture.Contact, FakeCustomerCareClient.New));
        this._care.Totals = new(OpStatus.Ok, 4, 0, 0, 0, [new(FakeCustomerCareClient.New, 1, 0)]);

        Enter(vm);

        Assert.Equal("3 khách chưa vào bước nào", vm.Customers.NoStepText);
        vm.Customers.ShowListCommand.Execute(null);
        Assert.False(vm.Customers.HasNoStepLine);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task TheNumberOnTheTab_CountsOnlyTheMembersOwnOverdueTasks() => this.RunAsync(async vm =>
    {
        Assert.False(vm.CustomerDue.HasAny);
        this._care.Customers.Clear();
        this._care.Customers.Add(Entry("Lan", ChannelVmFixture.Contact, due: s_now.AddHours(-1), taskMember: ChannelSessionFixture.Me));
        this._care.Customers.Add(Entry("Minh", s_minh, due: s_now.AddHours(-1), taskMember: s_colleague));

        // A task push is counted a little later, once for a burst.
        this._care.PushTask(ChannelVmFixture.Contact, null);
        this._care.PushTask(s_minh, null);
        Assert.Empty(this._care.Requests);
        this._time.Advance(TimeSpan.FromSeconds(2));
        await UntilAsync(() => vm.CustomerDue.HasAny).ConfigureAwait(true);

        Assert.Equal("1", vm.CustomerDue.Text);
        Assert.Equal("CRM, 1 việc quá hẹn", vm.CustomerDue.AccessibleName);
        CustomerListRequest read = Assert.Single(this._care.Requests).Request;
        Assert.Equal((CustomerListFilter.Overdue, true), (read.Filter, read.Mine));
    });

    // Before anything is loaded: an account shown from its cache has its number without waiting.
    [SingleThreadFact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The workspace owns and disposes the session.")]
    public async Task TheNumberOnTheTab_IsThereAsSoonAsTheWorkspaceIs()
    {
        this._care.Customers.Add(Entry("Vy", Guid.NewGuid(), due: s_now.AddHours(-1), taskMember: ChannelSessionFixture.Me));
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.Create([OmnichannelPermissions.Read]));
        _ = session.CustomerCareClient.Returns(this._care);

        WorkspaceViewModel vm = new(session, new SingleThreadUIDispatcher(), this._loc, new FakeFilePickerService(), this._time);
        await using (vm.ConfigureAwait(true))
        {
            Assert.Equal("1", vm.CustomerDue.Text);
        }
    }

    [Fact]
    public Task TheNumberOnTheTab_StopsAt99() => this.RunAsync(async vm =>
    {
        List<CustomerListEntry> many = [.. Enumerable.Range(0, 60).Select(_ => Guid.NewGuid()).Select(id => Entry("K", id, due: s_now.AddHours(-1), taskMember: ChannelSessionFixture.Me))];
        this._care.Page = (_, _) => new(OpStatus.Ok, many, many[^1].Key);

        this._care.PushDue(TaskFor(ChannelVmFixture.Contact, s_now));
        this._time.Advance(TimeSpan.FromSeconds(2));
        await UntilAsync(() => vm.CustomerDue.HasAny).ConfigureAwait(true);

        Assert.Equal("99+", vm.CustomerDue.Text);
        Assert.Equal(2, this._care.Requests.Count);
    });

    [Fact]
    public Task TheLineBesideAConversation_OpensItsRecordInTheSection() => this.RunAsync(async vm =>
    {
        await vm.SelectRoomAsync(ChannelVmFixture.Room).ConfigureAwait(true);
        this._care.PushDeal(Deal(ChannelVmFixture.Contact));
        await UntilAsync(() => vm.CustomerCare.HasFoldedLine).ConfigureAwait(true);
        Assert.Equal("Mới", vm.CustomerCare.LineName);

        await vm.OpenCustomerRecordCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(WorkspaceSection.Crm, vm.Navigation.ActiveSection);
        Assert.Equal((ChannelVmFixture.Contact, "Lan"), (vm.Customers.Record.ContactId, vm.Customers.Record.Name));
        Assert.True(vm.Customers.Record.IsReady);
        Assert.True(vm.CustomerCare.IsVisible);
    });

    [Fact]
    public Task WithoutADealOrATask_TheLineSaysToStartCare() => this.RunAsync(async vm =>
    {
        await vm.SelectRoomAsync(ChannelVmFixture.Room).ConfigureAwait(true);

        Assert.False(vm.CustomerCare.HasFoldedLine);
        Assert.Equal("Bắt đầu chăm sóc", vm.CustomerCare.LineName);
    });

    [Fact]
    public Task InTheSection_AnotherChannelOfTheRecord_IsOpenedInTheInbox()
    {
        this._secondChannel = Guid.NewGuid();
        return this.RunAsync(async vm =>
        {
            Show(vm);
            vm.Customers.OpenCommand.Execute(vm.Customers.Rows.Single(static r => r.Name == "Lan"));
            await UntilAsync(() => vm.Customers.Record.IsReady).ConfigureAwait(true);

            await vm.CustomerInfo.CustomerChannels.OpenCommand
                .ExecuteAsync(vm.CustomerInfo.CustomerChannels.Rows.Single(static r => !r.IsOpen)).ConfigureAwait(true);

            await UntilAsync(() => vm.Room.ActiveRoomId == this._secondChannel).ConfigureAwait(true);
            Assert.Equal(WorkspaceSection.Omnichannel, vm.Navigation.ActiveSection);
            Assert.Equal(this._secondChannel, vm.ConversationList.SelectedConversation?.RoomId);
        });
    }

    [Fact]
    public Task TheRecord_ClosesWhenItsConversationGoes() => this.RunAsync(async vm =>
    {
        Show(vm);
        vm.Customers.OpenCommand.Execute(vm.Customers.Rows.Single(static r => r.Name == "Minh"));

        this._session.CustomerConversations.OmnichannelConversationGone += Raise.Event<Action<Guid>>(Room(s_minh));
        await UntilAsync(() => !vm.Customers.Record.IsOpen).ConfigureAwait(true);
    });

    [Fact]
    public Task TheRecord_ClosesWithTheRightToRead() => this.RunAsync(async vm =>
    {
        Show(vm);
        vm.Customers.OpenCommand.Execute(vm.Customers.Rows[0]);

        _ = this._session.OmnichannelPermissions.Returns(OmnichannelPermissionSet.Empty);
        this._session.OmnichannelPermissionsChanged += Raise.Event<Action<OmnichannelPermissionSet>>(OmnichannelPermissionSet.Empty);

        await UntilAsync(() => !vm.Customers.Record.IsOpen).ConfigureAwait(true);
    });

    [Fact]
    public Task TheOpenRecordsCard_StaysMarkedOnTheBoard() => this.RunAsync(async vm =>
    {
        this.Board(("Lan", ChannelVmFixture.Contact, FakeCustomerCareClient.New));
        Show(vm);
        vm.Customers.OpenCommand.Execute(vm.Customers.Rows[0]);

        vm.Customers.ShowBoardCommand.Execute(null);

        Assert.True(Assert.Single(vm.Customers.Columns[0].Rows).IsRecordOpen);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task ARecord_OpensTheCareCardUnfolded() => this.RunAsync(async vm =>
    {
        vm.Room.DetailsDrawer.IsCareExpanded = false;
        Show(vm);

        vm.Customers.OpenCommand.Execute(vm.Customers.Rows[0]);

        Assert.True(vm.Room.DetailsDrawer.IsCareExpanded);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task AConversationOnlyARecordOpened_IsNotOnScreenInTheInbox() => this.RunAsync(async vm =>
    {
        Show(vm);
        vm.Customers.OpenCommand.Execute(vm.Customers.Rows.Single(static r => r.Name == "Minh"));
        await UntilAsync(() => vm.Customers.Record.IsReady).ConfigureAwait(true);
        this._session.ClearReceivedCalls();

        await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);

        Assert.NotEqual(Room(s_minh), vm.Room.ActiveRoomId);
        _ = await this._session.DidNotReceive().MarkReadAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    });

    [Fact]
    public Task Message_PressedWhileTheRecordStillOpensItsConversation_GoesToTheInbox() => this.RunAsync(async vm =>
    {
        Guid older = Guid.NewGuid();
        ConversationRoomItem room = new()
        {
            RoomId = older,
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            ExternalChannel = ChannelKind.ZaloPersonal,
            Title = "Vy",
            ChannelContactId = Guid.NewGuid(),
            LastActivityAtUtc = s_now,
        };
        TaskCompletionSource<(OpStatus, ConversationRoomItem?)> known = new();
        _ = this._session.CustomerConversations.MakeOmnichannelConversationKnownAsync(older, Arg.Any<CancellationToken>()).Returns(known.Task);
        this._care.Customers.Clear();
        this._care.Customers.Add(Entry("Vy", room.ChannelContactId) with { ConversationId = older });
        Show(vm);
        vm.Customers.OpenCommand.Execute(vm.Customers.Rows[0]);

        System.Threading.Tasks.Task message = vm.Customers.Record.MessageCommand.ExecuteAsync(null);
        known.SetResult((OpStatus.Ok, room));
        await message.ConfigureAwait(true);

        await UntilAsync(() => vm.Navigation.ActiveSection == WorkspaceSection.Omnichannel).ConfigureAwait(true);
        Assert.Equal(older, vm.Room.ActiveRoomId);
    });

    [Fact]
    public Task OnAPhone_LeavingTheRecordForTheInbox_LeavesItsConversation() => this.RunAsync(async vm =>
    {
        vm.Navigation.IsCompactLayout = true;
        Show(vm);
        vm.Customers.OpenCommand.Execute(vm.Customers.Rows.Single(static r => r.Name == "Minh"));
        await UntilAsync(() => vm.Customers.Record.IsReady).ConfigureAwait(true);

        await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);

        // Left open, a tap on its row would only bring it on screen instead of opening it.
        Assert.Equal(Guid.Empty, vm.Room.ActiveRoomId);
    });

    [Fact]
    public Task TheNumberOnTheTab_GoesWithTheRightToRead() => this.RunAsync(async vm =>
    {
        this._care.Customers.Clear();
        this._care.Customers.Add(Entry("Lan", ChannelVmFixture.Contact, due: s_now.AddHours(-1), taskMember: ChannelSessionFixture.Me));
        this._care.PushDue(TaskFor(ChannelVmFixture.Contact, s_now));
        this._time.Advance(TimeSpan.FromSeconds(2));
        await UntilAsync(() => vm.CustomerDue.HasAny).ConfigureAwait(true);

        _ = this._session.OmnichannelPermissions.Returns(OmnichannelPermissionSet.Empty);
        this._session.OmnichannelPermissionsChanged += Raise.Event<Action<OmnichannelPermissionSet>>(OmnichannelPermissionSet.Empty);

        await UntilAsync(() => !vm.CustomerDue.HasAny).ConfigureAwait(true);
    });

    private static CustomerListEntry OnStep(string name, Guid contact, Guid stage)
    {
        CustomerListEntry entry = Entry(name, contact);
        return entry with { Deal = entry.Deal! with { StageId = stage } };
    }

    private static void Enter(WorkspaceViewModel vm) => vm.SwitchSectionCommand.Execute(WorkspaceSection.Crm);

    // These customers, each with a deal on the step named, listed by step as the server does.
    private void Board(params (string Name, Guid Contact, Guid Stage)[] customers)
    {
        this._care.Customers.Clear();
        foreach ((string name, Guid contact, Guid stage) in customers)
        {
            CustomerListEntry entry = OnStep(name, contact, stage);
            this._care.Customers.Add(entry);
            this._care.Deals.Add(entry.Deal!);
        }

        this._care.Page = (request, _) => new(
            OpStatus.Ok,
            [.. this._care.Customers.Where(e => request.StageId == Guid.Empty || e.Deal!.StageId == request.StageId)],
            null);
        this._care.Totals = new(OpStatus.Ok, customers.Length + 1, 0, 0, 0, [new(FakeCustomerCareClient.New, 2, 0)]);
    }
}
