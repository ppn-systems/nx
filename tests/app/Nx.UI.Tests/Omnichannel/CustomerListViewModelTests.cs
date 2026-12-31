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
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Contracts.Omnichannel.FollowUps;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Common;
using Nx.UI.ViewModels.Workspace.Customers;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

/// <summary>The customers in care, driven through the workspace so that every wire to it is under test.</summary>
public sealed partial class CustomerListViewModelTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_minh = Guid.Parse("01930000-0000-7000-8000-00000000e302");
    private static readonly Guid s_colleague = Guid.Parse("01930000-0000-7000-8000-00000000f109");
    private static readonly Guid s_picture = Guid.Parse("01930000-0000-7000-8000-00000000f900");
    private static readonly Guid s_gone = Guid.Parse("01930000-0000-7000-8000-00000000e299");

    private readonly CountingTimeProvider _time = new(s_now);
    private readonly FakeCustomerCareClient _care = new();
    private readonly LocalizationService _loc = new();
    private IWorkspaceSession _session = null!;

    // Set before RunAsync to give Lan a second conversation.
    private Guid _secondChannel;

    // Set before RunAsync to give Lan's conversation an open deal on this step in the inbox.
    private Guid _inboxStage;

    [Fact]
    public Task TheSection_IsThereOnlyWithTheRightToRead() => this.RunAsync(
        async vm =>
        {
            Assert.False(vm.Customers.IsAvailable);

            Show(vm);

            Assert.False(vm.Customers.IsShown);
            Assert.Empty(this._care.Requests);
            await Task.CompletedTask.ConfigureAwait(true);
        },
        permissions: []);

    [Fact]
    public Task TheSection_IsReadOnlyWhileOnScreen_AndTheViewHolds() => this.RunAsync(async vm =>
    {
        Assert.True(vm.Customers.IsAvailable);
        Assert.False(vm.Customers.IsShown);
        Assert.Empty(this._care.Requests);
        int deals = this._care.DealListeners;
        int tasks = this._care.TaskListeners;

        Show(vm);

        Assert.True(vm.Customers.IsShown);
        Assert.True(vm.Customers.IsList);
        Assert.Equal(["Lan", "Minh"], Names(vm));
        Assert.Equal((deals + 1, tasks + 1), (this._care.DealListeners, this._care.TaskListeners));

        await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.InternalChat).ConfigureAwait(true);

        Assert.False(vm.Customers.IsShown);
        Assert.True(vm.Customers.IsList);
        Assert.Equal((deals, tasks), (this._care.DealListeners, this._care.TaskListeners));

        await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Crm).ConfigureAwait(true);

        Assert.True(vm.Customers.IsShown);
        Assert.Equal(2, this._care.Requests.Count);

        Leave(vm);

        Assert.False(vm.Customers.IsShown);
        Assert.Equal((deals, tasks), (this._care.DealListeners, this._care.TaskListeners));
    });

    [Fact]
    public Task TheChips_CountFromTheTotals_AndAZeroStays() => this.RunAsync(async vm =>
    {
        this._care.Totals = new(OpStatus.Ok, 5, 0, 2, 1, []);
        Show(vm);

        Assert.Equal(["Tất cả 5", "Quá hẹn 0", "Hôm nay 2", "Chưa hẹn 1"], vm.Customers.Chips.Select(c => $"{c.Label} {c.CountText}"));
        Assert.Equal("Quá hẹn: 0 khách", vm.Customers.Chips[1].AccessibleName);

        vm.Customers.ChooseChipCommand.Execute(vm.Customers.Chips[1]);

        Assert.Equal(CustomerListFilter.Overdue, this.Listed.Filter);
        Assert.True(vm.Customers.Chips[1].IsSelected);
        Assert.False(vm.Customers.Chips[0].IsSelected);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task TheFilterButton_ShowsAnActiveStepAndAChangedMine() => this.RunAsync(async vm =>
    {
        Show(vm);
        Assert.True(vm.Customers.IsMineOnly);
        Assert.True(this._care.Requests[^1].Request.Mine);
        Assert.False(vm.Customers.HasExtraFilter);
        Assert.Equal("Lọc", vm.Customers.FilterText);
        Assert.Equal(["Tất cả bước", "Mới: 2 khách, 7.000.000\u00A0₫", "Báo giá: 0 khách"], vm.Customers.Steps.Select(s => s.Text));

        vm.Customers.ChooseStepCommand.Execute(vm.Customers.Steps[2]);

        Assert.Equal(FakeCustomerCareClient.Quoting, this.Listed.StageId);
        Assert.True(vm.Customers.HasExtraFilter);
        Assert.Equal("Báo giá", vm.Customers.FilterText);

        vm.Customers.IsMineOnly = false;

        Assert.False(this._care.Requests[^1].Request.Mine);
        Assert.False(this._care.TotalsRequests[^1].Mine);
        Assert.Equal("Báo giá · Mọi người", vm.Customers.FilterText);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task SomebodyWhoAssigns_StartsWithEverybody() => this.RunAsync(
        async vm =>
        {
            Show(vm);

            Assert.False(vm.Customers.IsMineOnly);
            Assert.False(this._care.Requests[^1].Request.Mine);
            Assert.False(vm.Customers.HasExtraFilter);
            await Task.CompletedTask.ConfigureAwait(true);
        },
        permissions: [OmnichannelPermissions.Read, OmnichannelPermissions.Handle, OmnichannelPermissions.Assign]);

    [Fact]
    public Task ANewRight_ChangesWhoseCustomersAreListed() => this.RunAsync(async vm =>
    {
        Show(vm);
        _ = this._session.OmnichannelPermissions.Returns(OmnichannelPermissionSet.All);

        this._session.OmnichannelPermissionsChanged += Raise.Event<Action<OmnichannelPermissionSet>>(OmnichannelPermissionSet.All);

        Assert.False(vm.Customers.IsMineOnly);
        Assert.False(this._care.Requests[^1].Request.Mine);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task LosingTheRightToRead_TakesTheRowsAndTheSwitchAway() => this.RunAsync(async vm =>
    {
        Show(vm);
        _ = this._session.OmnichannelPermissions.Returns(OmnichannelPermissionSet.Empty);

        this._session.OmnichannelPermissionsChanged += Raise.Event<Action<OmnichannelPermissionSet>>(OmnichannelPermissionSet.Empty);

        Assert.False(vm.Customers.IsAvailable);
        Assert.False(vm.Customers.IsShown);
        Assert.Empty(vm.Customers.Rows);
        Assert.Equal(WorkspaceSection.InternalChat, vm.Navigation.ActiveSection);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task ARow_SaysWhoTheyAreWhereTheyStandAndWhatIsNext() => this.RunAsync(async vm =>
    {
        this._care.Names[s_colleague] = "Trần Bảo";
        this._care.Customers.Clear();
        this._care.Customers.Add(Entry("Lan", ChannelVmFixture.Contact, amount: 45_000_000, due: s_now.AddDays(-2), assignee: s_colleague));
        this._care.Customers.Add(Entry("Minh", s_minh));
        Show(vm);

        CustomerRowViewModel lan = vm.Customers.Rows[0];
        Assert.Equal("LA", lan.Initials);
        Assert.Equal("Mới", lan.StepName);
        Assert.Equal("Gọi · Quá hẹn 2 ngày", lan.TaskText);
        Assert.True(lan.IsOverdue);
        Assert.True(lan.HasAssignee);
        Assert.Equal("TB", lan.AssigneeInitials);
        Assert.Contains("Lan, Zalo", lan.AccessibleName, StringComparison.Ordinal);
        Assert.EndsWith("Gọi · Quá hẹn 2 ngày, Giao cho Trần Bảo", lan.AccessibleName, StringComparison.Ordinal);
        Assert.DoesNotContain("0901234567", lan.AccessibleName, StringComparison.Ordinal);

        // The row's deal has an amount, and the row does not say it.
        Assert.DoesNotContain("45.000.000", lan.AccessibleName, StringComparison.Ordinal);

        CustomerRowViewModel minh = vm.Customers.Rows[1];
        Assert.Equal("Chưa hẹn", minh.TaskText);
        Assert.False(minh.IsOverdue);
        Assert.False(minh.HasAssignee);
        Assert.False(minh.HasActions);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task TheEndOfTheDay_IsTheDevicesOwn_AlsoWhenTheClockChanges() => this.RunAsync(async vm =>
    {
        // The clock goes back one hour in the night to the first of November: that day is 25 hours long.
        TimeZoneInfo zone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        this._time.SetLocalTimeZone(zone);
        this._time.SetUtcNow(new DateTimeOffset(2027, 11, 7, 4, 30, 0, TimeSpan.Zero));
        Show(vm);

        DateTimeOffset expected = new DateTimeOffset(2027, 11, 8, 5, 0, 0, TimeSpan.Zero).AddMilliseconds(-1);
        Assert.Equal(expected, this._care.Requests[^1].Request.EndOfDayUtc);
        Assert.Equal(expected, this._care.TotalsRequests[^1].EndOfDayUtc);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task LoadingNothingAndNothingForTheFilter_AreDifferentStates() => this.RunAsync(async vm =>
    {
        this._care.Customers.Clear();
        TaskCompletionSource hold = new();
        this._care.HoldList = hold;
        Show(vm);

        // Loading is said only once a placeholder stands there.
        Assert.False(vm.Customers.IsLoading);
        Assert.False(vm.Customers.IsEmpty);
        this._time.Advance(LoadingPlaceholder.ShowDelay);
        Assert.True(vm.Customers.IsLoading);

        hold.SetResult();
        await Task.Yield();
        this._time.Advance(LoadingPlaceholder.MinimumShown);

        Assert.False(vm.Customers.IsLoading);
        Assert.True(vm.Customers.IsEmpty);
        Assert.False(vm.Customers.IsNothingForFilter);

        vm.Customers.ChooseChipCommand.Execute(vm.Customers.Chips[1]);

        Assert.False(vm.Customers.IsEmpty);
        Assert.True(vm.Customers.IsNothingForFilter);
    });

    [Fact]
    public Task ARefusal_IsSaidAndNoReadIsOfferedAsAConnectionProblem() => this.RunAsync(async vm =>
    {
        this._care.ListStatus = OpStatus.Forbidden;
        Show(vm);

        Assert.True(vm.Customers.IsRefused);
        Assert.False(vm.Customers.IsOffline);
        Assert.False(vm.Customers.IsLoading);
        Assert.False(vm.Customers.IsEmpty);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task WithoutAConnection_TheLastRowsStay_AndTheNextOneReadsAgain() => this.RunAsync(async vm =>
    {
        Show(vm);
        ISessionConnectionWorkspaceSession connection = (ISessionConnectionWorkspaceSession)this._session;

        connection.ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Reconnecting);

        Assert.True(vm.Customers.IsOffline);
        Assert.Equal(["Lan", "Minh"], Names(vm));

        int reads = this._care.Requests.Count;
        connection.ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Connected);
        await UntilAsync(() => this._care.Requests.Count > reads).ConfigureAwait(true);

        Assert.False(vm.Customers.IsOffline);
    });

    [Fact]
    public Task AReadThatFails_KeepsTheRows_AndRetryReadsAgain() => this.RunAsync(async vm =>
    {
        Show(vm);
        this._care.ListStatus = OpStatus.Unavailable;

        await vm.Customers.RetryCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.True(vm.Customers.IsOffline);
        Assert.Equal(["Lan", "Minh"], Names(vm));

        this._care.ListStatus = OpStatus.Ok;
        await vm.Customers.RetryCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.False(vm.Customers.IsOffline);
    });

    [Fact]
    public Task AnAnswerToAnOlderFilter_NeverLands() => this.RunAsync(async vm =>
    {
        TaskCompletionSource hold = new();
        this._care.HoldList = hold;
        Show(vm);
        this._care.Customers.RemoveAt(0);
        vm.Customers.ChooseChipCommand.Execute(vm.Customers.Chips[3]);
        Assert.Equal(["Minh"], Names(vm));

        hold.SetResult();
        await Task.Yield();

        Assert.Equal(["Minh"], Names(vm));
    });

    [Fact]
    public Task APush_ChangesTheRowInPlace_AndAReadSentBeforeItDoesNotPutTheOldBack() => this.RunAsync(async vm =>
    {
        Show(vm);
        CustomerRowViewModel lan = vm.Customers.Rows[0];
        vm.Customers.OpenCommand.Execute(lan);
        TaskCompletionSource hold = new();
        this._care.HoldList = hold;
        Task read = vm.Customers.RetryCommand.ExecuteAsync(null);

        this._care.PushTask(ChannelVmFixture.Contact, TaskFor(ChannelVmFixture.Contact, s_now.AddDays(3), version: 2));
        this._care.PushDeal(Deal(ChannelVmFixture.Contact, amount: 9_000_000, version: 2) with { StageId = FakeCustomerCareClient.Quoting });

        hold.SetResult();
        await read.ConfigureAwait(true);

        Assert.Same(lan, vm.Customers.Rows[0]);
        Assert.True(lan.IsRecordOpen);
        Assert.Equal("Báo giá", lan.StepName);
        Assert.DoesNotContain("9.000.000", lan.AccessibleName, StringComparison.Ordinal);
        Assert.Contains("21/12", lan.TaskText, StringComparison.Ordinal);
    });

    [Fact]
    public Task ARowThatNoLongerFits_Leaves_AndOneNotListedIsNotAdded() => this.RunAsync(async vm =>
    {
        Show(vm);

        this._care.PushDeal(Deal(s_minh, outcome: DealOutcome.Lost, version: 2));
        this._care.PushTask(Guid.NewGuid(), TaskFor(Guid.NewGuid(), s_now.AddHours(1)));

        Assert.Equal(["Lan"], Names(vm));
        await System.Threading.Tasks.Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task UnderMine_ATaskHandedToAColleague_TakesTheRowAway_OnlyWhenTheTaskWasTheReason() => this.RunAsync(async vm =>
    {
        this._care.Customers.Clear();
        this._care.Customers.Add(Entry("Lan", ChannelVmFixture.Contact, due: s_now.AddHours(2), assignee: s_colleague, taskMember: ChannelSessionFixture.Me));
        // Listed under "mine" for another conversation of theirs, which the list does not name.
        this._care.Customers.Add(Entry("Minh", s_minh, due: s_now.AddHours(3), assignee: s_colleague, taskMember: s_colleague));
        Show(vm);

        this._care.PushTask(s_minh, TaskFor(s_minh, s_now.AddHours(4), version: 2, member: s_colleague));
        this._care.PushTask(ChannelVmFixture.Contact, TaskFor(ChannelVmFixture.Contact, s_now.AddHours(2), version: 2, member: s_colleague));

        Assert.Equal(["Minh"], Names(vm));
        await System.Threading.Tasks.Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task NewTotals_AreAskedAtMostOnceInTwoSeconds() => this.RunAsync(async vm =>
    {
        Show(vm);
        this._time.Advance(TimeSpan.FromSeconds(5));
        int asked = this._care.TotalsRequests.Count;

        for (int version = 2; version < 6; version++)
        {
            this._care.PushDeal(Deal(ChannelVmFixture.Contact, version: version));
        }

        Assert.Equal(asked + 1, this._care.TotalsRequests.Count);

        this._time.Advance(TimeSpan.FromSeconds(2));
        await UntilAsync(() => this._care.TotalsRequests.Count == asked + 2).ConfigureAwait(true);

        this._time.Advance(TimeSpan.FromSeconds(10));

        await SettleAsync().ConfigureAwait(true);
        Assert.Equal(asked + 2, this._care.TotalsRequests.Count);
    });

    [Fact]
    public Task APlainMessage_AsksNoTotals() => this.RunAsync(async vm =>
    {
        Show(vm);
        this.Hear(Conversation(1));
        int asked = this._care.TotalsRequests.Count;

        this.Hear(Conversation(2));

        Assert.Equal(asked, this._care.TotalsRequests.Count);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Theory]
    [InlineData("assignee")]
    [InlineData("step")]
    public Task AChangedConversation_AsksTheTotalsOnce(string changed) => this.RunAsync(async vm =>
    {
        Show(vm);
        this.Hear(Conversation(1));
        int asked = this._care.TotalsRequests.Count;
        ConversationRoomItem next = changed == "step"
            ? Conversation(2) with { OpenDealStageId = FakeCustomerCareClient.Quoting }
            : Conversation(2) with { AssigneeMemberIds = [s_colleague] };

        this.Hear(next);
        this.Hear(next with { LastSeq = 3 });

        Assert.Equal(asked + 1, this._care.TotalsRequests.Count);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task TwoConversationsOfOneContact_DoNotAlternate() => this.RunAsync(async vm =>
    {
        Show(vm);
        ConversationRoomItem second = Conversation(1) with { RoomId = Guid.NewGuid(), AssigneeMemberIds = [s_colleague] };
        this.Hear(Conversation(1));
        this.Hear(second);
        int asked = this._care.TotalsRequests.Count;

        this.Hear(Conversation(2));
        this.Hear(second with { LastSeq = 2 });

        Assert.Equal(asked, this._care.TotalsRequests.Count);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task APlainMessageAfterAFailedRead_AsksAgain() => this.RunAsync(async vm =>
    {
        Show(vm);
        this._care.Totals = new(OpStatus.Unavailable, 0, 0, 0, 0, []);
        this.Hear(Conversation(1));
        int asked = this._care.TotalsRequests.Count;

        this.Hear(Conversation(2));

        Assert.Equal(asked + 1, this._care.TotalsRequests.Count);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task AConversationHandedBack_AsksTheTotalsAgain() => this.RunAsync(async vm =>
    {
        Show(vm);
        this.Hear(Conversation(1));
        this._session.OmnichannelConversationGone += Raise.Event<Action<Guid>>(ChannelVmFixture.Room);
        // Taking the row away reads the totals itself: that read is over before counting.
        this._time.Advance(TimeSpan.FromSeconds(5));
        await SettleAsync().ConfigureAwait(true);
        int asked = this._care.TotalsRequests.Count;

        this.Hear(Conversation(2));

        Assert.Equal(asked + 1, this._care.TotalsRequests.Count);
    });

    [Fact]
    public Task WhenATaskPassesItsTime_AndAtMidnight_TheListIsReadAgain() => this.RunAsync(async vm =>
    {
        this._care.Customers.Clear();
        this._care.Customers.Add(Entry("Lan", ChannelVmFixture.Contact, due: s_now.AddMinutes(30)));
        Show(vm);
        int reads = this._care.Requests.Count;

        this._time.Advance(TimeSpan.FromMinutes(29));
        await SettleAsync().ConfigureAwait(true);
        Assert.Equal(reads, this._care.Requests.Count);
        Assert.False(vm.Customers.Rows[0].IsOverdue);

        this._time.Advance(TimeSpan.FromMinutes(1));
        await UntilAsync(() => this._care.Requests.Count == reads + 1).ConfigureAwait(true);
        Assert.True(vm.Customers.Rows[0].IsOverdue);

        this._time.Advance(s_now.Date.AddDays(1) - this._time.GetUtcNow().UtcDateTime);
        await UntilAsync(() => this._care.Requests.Count == reads + 2).ConfigureAwait(true);
        Assert.Equal(new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero).AddMilliseconds(-1), this._care.Requests[^1].Request.EndOfDayUtc);

        Leave(vm);
        this._time.Advance(TimeSpan.FromDays(2));
        await SettleAsync().ConfigureAwait(true);

        Assert.Equal(reads + 2, this._care.Requests.Count);
    });

    [Fact]
    public Task TheNextPage_IsReadAtTheEnd_AndARefreshKeepsWhatIsBelowTheFirst() => this.RunAsync(async vm =>
    {
        List<CustomerListEntry> all = [.. Enumerable.Range(0, 75).Select(i => Entry($"K{i:00}", new Guid(i + 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0), due: s_now.AddDays(1).AddMinutes(i)))];
        this._care.Page = (_, after) => after is null
            ? new(OpStatus.Ok, all[..50], all[49].Key)
            : new(OpStatus.Ok, all[50..], null);
        Show(vm);
        Assert.Equal(50, vm.Customers.Rows.Count);

        await vm.Customers.LoadMoreCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(all[49].Key, this._care.Requests[^1].After);
        Assert.Equal(75, vm.Customers.Rows.Count);
        CustomerRowViewModel last = vm.Customers.Rows[^1];

        await vm.Customers.RetryCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(75, vm.Customers.Rows.Count);
        Assert.Same(last, vm.Customers.Rows[^1]);
        int reads = this._care.Requests.Count;
        await vm.Customers.LoadMoreCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.Equal(reads, this._care.Requests.Count);
    });

    [Fact]
    public Task FinishingATask_IsSentOnce_AlsoAfterGoingAwayAndBack() => this.RunAsync(async vm =>
    {
        this.WithTask();
        Show(vm);
        TaskCompletionSource hold = new();
        this._care.HoldFinish = hold;

        Task first = vm.Customers.FinishCommand.ExecuteAsync(vm.Customers.Rows[0]);
        Leave(vm);
        Show(vm);
        await vm.Customers.FinishCommand.ExecuteAsync(vm.Customers.Rows[0]).ConfigureAwait(true);

        _ = Assert.Single(this._care.Calls, c => c.StartsWith("finish", StringComparison.Ordinal));
        Assert.Contains(this._loc.Get("CareBusy"), vm.Customers.Notice, StringComparison.Ordinal);

        hold.SetResult();
        await first.ConfigureAwait(true);
    });

    [Fact]
    public Task TheCardAndTheList_DoNotWriteTheSameCustomerAtOnce() => this.RunAsync(async vm =>
    {
        this.WithTask();
        Show(vm);
        await vm.SelectRoomAsync(ChannelVmFixture.Room).ConfigureAwait(true);
        TaskCompletionSource hold = new();
        this._care.HoldFinish = hold;

        this._care.PushTask(ChannelVmFixture.Contact, this._care.Tasks[0]);
        Assert.True(vm.CustomerCare.HasTask);
        Task card = vm.CustomerCare.FinishTaskCommand.ExecuteAsync(null);
        Assert.False(card.IsCompleted);
        await vm.Customers.FinishCommand.ExecuteAsync(vm.Customers.Rows[0]).ConfigureAwait(true);

        _ = Assert.Single(this._care.Calls, c => c.StartsWith("finish", StringComparison.Ordinal));
        hold.SetResult();
        await card.ConfigureAwait(true);
    });

    [Fact]
    public Task AFinishedTask_LeavesTheRowWithoutOne() => this.RunAsync(async vm =>
    {
        this.WithTask();
        Show(vm);

        await vm.Customers.FinishCommand.ExecuteAsync(vm.Customers.Rows[0]).ConfigureAwait(true);

        Assert.Equal("finish 1", this._care.Calls.Last(c => c.StartsWith("finish", StringComparison.Ordinal)));
        Assert.Equal("Chưa hẹn", vm.Customers.Rows[0].TaskText);
        Assert.Equal(string.Empty, vm.Customers.Notice);
    });

    [Fact]
    public Task ARefusedWrite_IsSaid_AlsoWhenTheListWasLeft() => this.RunAsync(async vm =>
    {
        this.WithTask();
        Show(vm);
        this._care.Refusal = OpStatus.Forbidden;

        await vm.Customers.FinishCommand.ExecuteAsync(vm.Customers.Rows[0]).ConfigureAwait(true);

        Assert.Equal("Lan: " + this._loc.Get("CareForbidden"), vm.Customers.Notice);
        vm.Customers.DismissNoticeCommand.Execute(null);
        Assert.False(vm.Customers.HasNotice);

        this._care.Refusal = OpStatus.Stale;
        TaskCompletionSource hold = new();
        this._care.HoldSet = hold;
        vm.Customers.RescheduleCommand.Execute(vm.Customers.Rows[0]);
        vm.Customers.TaskForm.ChooseTimeCommand.Execute(vm.Customers.TaskForm.Times[^1]);
        Leave(vm);
        hold.SetResult();
        await UntilAsync(() => vm.ActionBanner.Text.Length > 0).ConfigureAwait(true);

        Assert.Equal("Lan: " + this._loc.Get("CareStale"), vm.ActionBanner.Text);
    });

    [Fact]
    public Task MovingATask_ChangesOnlyTheTime() => this.RunAsync(async vm =>
    {
        this.WithTask(FollowUpKind.Meet, "Mang hợp đồng", s_colleague);
        Show(vm);

        vm.Customers.RescheduleCommand.Execute(vm.Customers.Rows[0]);

        Assert.True(vm.Customers.TaskForm.IsOpen);
        Assert.Equal("Dời hẹn: Lan", vm.Customers.RescheduleTitle);
        vm.Customers.TaskForm.ChooseTimeCommand.Execute(vm.Customers.TaskForm.Times[^1]);

        Assert.Equal(FollowUpKind.Meet, this._care.Draft!.Kind);
        Assert.Equal("Mang hợp đồng", this._care.Draft.Note);
        Assert.Equal(s_colleague, this._care.Draft.MemberId);
        Assert.False(vm.Customers.TaskForm.IsOpen);
        await System.Threading.Tasks.Task.CompletedTask.ConfigureAwait(true);
    });

    // The server refuses a task written through no conversation, so it is written for the customer named alone.
    [Fact]
    public Task MovingATaskWithoutAConversation_NamesTheCustomer() => this.RunAsync(async vm =>
    {
        this.WithTask();
        CustomerListEntry row = this._care.Customers[0];
        this._care.Customers[0] = row with { ConversationId = Guid.Empty, Task = row.Task! with { ConversationId = Guid.Empty } };
        Show(vm);

        vm.Customers.RescheduleCommand.Execute(vm.Customers.Rows[0]);
        vm.Customers.TaskForm.ChooseTimeCommand.Execute(vm.Customers.TaskForm.Times[^1]);

        Assert.Equal($"set contact {ChannelVmFixture.Contact}", this._care.Calls.Single(static c => c.StartsWith("set", StringComparison.Ordinal)));
        Assert.False(vm.Customers.TaskForm.IsOpen);
        await System.Threading.Tasks.Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task ATaskAddedOnARecordWithoutAConversation_NamesTheCustomer() => this.RunAsync(async vm =>
    {
        this._care.Customers.Clear();
        this._care.Customers.Add(Entry("Minh", s_minh) with { ConversationId = Guid.Empty });
        Show(vm);
        vm.Customers.OpenCommand.Execute(vm.Customers.Rows[0]);

        vm.CustomerCare.AddTaskCommand.Execute(null);
        vm.CustomerCare.TaskForm.ChooseTimeCommand.Execute(vm.CustomerCare.TaskForm.Times[^1]);

        Assert.Equal($"set contact {s_minh}", this._care.Calls.Single(static c => c.StartsWith("set", StringComparison.Ordinal)));
        Assert.False(vm.CustomerCare.TaskForm.IsOpen);
        await System.Threading.Tasks.Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task ARefusedTime_StaysInTheForm() => this.RunAsync(async vm =>
    {
        this.WithTask();
        Show(vm);
        this._care.Refusal = OpStatus.Invalid;
        vm.Customers.RescheduleCommand.Execute(vm.Customers.Rows[0]);

        vm.Customers.TaskForm.ChooseTimeCommand.Execute(vm.Customers.TaskForm.Times[^1]);

        Assert.True(vm.Customers.TaskForm.IsOpen);
        Assert.Equal("Lan: " + this._loc.Get("CareWriteFailed"), vm.Customers.Notice);
        await System.Threading.Tasks.Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task AColleaguesChange_ClosesTheForm_AndSaysWhy() => this.RunAsync(async vm =>
    {
        this.WithTask();
        Show(vm);
        vm.Customers.RescheduleCommand.Execute(vm.Customers.Rows[0]);

        this._care.PushTask(ChannelVmFixture.Contact, TaskFor(ChannelVmFixture.Contact, s_now.AddDays(5), version: 2));

        Assert.False(vm.Customers.TaskForm.IsOpen);
        Assert.Equal("Lan: " + this._loc.Get("CareStale"), vm.Customers.Notice);
        await System.Threading.Tasks.Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task WithoutTheRightToHandle_ARowOffersNothing() => this.RunAsync(
        async vm =>
        {
            this.WithTask();
            Show(vm);

            Assert.False(vm.Customers.Rows[0].HasActions);
            await vm.Customers.FinishCommand.ExecuteAsync(vm.Customers.Rows[0]).ConfigureAwait(true);
            vm.Customers.RescheduleCommand.Execute(vm.Customers.Rows[0]);

            Assert.DoesNotContain(this._care.Calls, c => c.StartsWith("finish", StringComparison.Ordinal));
            Assert.False(vm.Customers.TaskForm.IsOpen);
        },
        permissions: [OmnichannelPermissions.Read]);

    [Fact]
    public Task OpeningARow_ShowsTheRecordInTheSection_AndItsConversationStaysUnseen() => this.RunAsync(async vm =>
    {
        Show(vm);
        vm.Navigation.IsCompactLayout = true;
        this._session.ClearReceivedCalls();

        vm.Customers.OpenCommand.Execute(vm.Customers.Rows[1]);
        await UntilAsync(() => vm.Customers.Record.IsReady).ConfigureAwait(true);

        Assert.Equal((s_minh, "Minh"), (vm.Customers.Record.ContactId, vm.Customers.Record.Name));
        Assert.Equal(Room(s_minh), vm.Room.ActiveRoomId);
        Assert.Equal(WorkspaceSection.Crm, vm.Navigation.ActiveSection);
        Assert.False(vm.Navigation.IsMobileConversationOpen);
        Assert.False(vm.Navigation.IsMobileBottomBarVisible);
        Assert.Null(vm.ConversationList.SelectedConversation);
        Assert.True(vm.Customers.Rows[1].IsRecordOpen);
        Assert.False(vm.Customers.Rows[0].IsRecordOpen);
        Assert.True(vm.CustomerCare.IsVisible);
        await SettleAsync().ConfigureAwait(true);
        _ = await this._session.DidNotReceive().MarkReadAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);

        vm.Customers.Record.CloseCommand.Execute(null);

        Assert.False(vm.Customers.Record.IsOpen);
        Assert.True(vm.Navigation.IsMobileBottomBarVisible);
        Assert.False(vm.Customers.Rows[1].IsRecordOpen);
    });

    [Fact]
    public Task Message_OpensTheConversationInTheInbox_WhereItIsRead_AndTheRecordIsKept() => this.RunAsync(async vm =>
    {
        Show(vm);
        vm.Customers.OpenCommand.Execute(vm.Customers.Rows[1]);
        await UntilAsync(() => vm.Customers.Record.IsReady).ConfigureAwait(true);
        CustomerRowViewModel minh = vm.Customers.Rows[1];
        this._session.ClearReceivedCalls();

        await vm.Customers.Record.MessageCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(WorkspaceSection.Omnichannel, vm.Navigation.ActiveSection);
        Assert.Equal(Room(s_minh), vm.Room.ActiveRoomId);
        Assert.Equal(Room(s_minh), vm.ConversationList.SelectedConversation?.RoomId);
        await UntilAsync(() => this._session.ReceivedCalls().Any(c => c.GetMethodInfo().Name == nameof(IWorkspaceSession.MarkReadAsync))).ConfigureAwait(true);
        _ = await this._session.Received().MarkReadAsync(Room(s_minh), 1, Arg.Any<CancellationToken>()).ConfigureAwait(true);

        await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Crm).ConfigureAwait(true);

        Assert.Equal(s_minh, vm.Customers.Record.ContactId);
        Assert.Same(minh, vm.Customers.Rows[1]);
        Assert.True(minh.IsRecordOpen);
    });

    [Fact]
    public Task ARecordOnly_DoesNotMoveTheInboxFromTheConversationItWasLeftWith() => this.RunAsync(async vm =>
    {
        await vm.SelectRoomAsync(ChannelVmFixture.Room).ConfigureAwait(true);
        Show(vm);
        vm.Customers.OpenCommand.Execute(vm.Customers.Rows[1]);
        await UntilAsync(() => vm.Room.ActiveRoomId == Room(s_minh)).ConfigureAwait(true);

        await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);

        await UntilAsync(() => vm.Room.ActiveRoomId == ChannelVmFixture.Room).ConfigureAwait(true);
        Assert.Equal(ChannelVmFixture.Room, vm.Room.ActiveRoomId);

        await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Crm).ConfigureAwait(true);

        // The inbox showed another conversation meanwhile: the record's panels are its own again.
        await UntilAsync(() => vm.Customers.Record.IsReady).ConfigureAwait(true);
        Assert.Equal(Room(s_minh), vm.Room.ActiveRoomId);
    });

    [Fact]
    public Task ARecordWithoutAConversation_HasCareAndNoMessageButton() => this.RunAsync(async vm =>
    {
        this._care.Customers.Clear();
        this._care.Customers.Add(Entry("Minh", s_minh) with { ConversationId = Guid.Empty });
        Show(vm);

        vm.Customers.OpenCommand.Execute(vm.Customers.Rows[0]);

        Assert.True(vm.Customers.Record.IsOpen);
        Assert.False(vm.Customers.Record.HasConversation);
        Assert.False(vm.Customers.Record.IsReady);
        Assert.True(vm.CustomerCare.IsVisible);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task AConversationThatCannotBeHad_IsSaid_AndItsPanelsStayShut() => this.RunAsync(async vm =>
    {
        this._care.Customers.Clear();
        this._care.Customers.Add(Entry("Lan", ChannelVmFixture.Contact) with { ConversationId = s_gone });
        Show(vm);

        vm.Customers.OpenCommand.Execute(vm.Customers.Rows[0]);
        await UntilAsync(() => vm.ActionBanner.Text.Length > 0).ConfigureAwait(true);

        Assert.Equal(this._loc.Get("ConversationGoneNotice"), vm.ActionBanner.Text);
        Assert.False(vm.Customers.Record.IsReady);
    });

    // Whatever the member does while a conversation is being fetched outranks the fetch.
    [Theory]
    [InlineData("another customer")]
    [InlineData("the record closed")]
    [InlineData("the section left")]
    public Task AnAnswerForAnOlderRecord_OpensNothing(string newer) => this.RunAsync(async vm =>
    {
        Guid room = Guid.NewGuid();
        this._care.Customers.Add(Entry("Xa", Guid.NewGuid()) with { ConversationId = room });
        Show(vm);
        TaskCompletionSource<(OpStatus, ConversationRoomItem?)> answer = new();
        _ = this._session.MakeOmnichannelConversationKnownAsync(room, Arg.Any<CancellationToken>()).Returns(answer.Task);
        vm.Customers.OpenCommand.Execute(vm.Customers.Rows[2]);
        switch (newer)
        {
            case "another customer":
                vm.Customers.OpenCommand.Execute(vm.Customers.Rows[1]);
                break;
            case "the record closed":
                vm.Customers.Record.CloseCommand.Execute(null);
                break;
            default:
                Leave(vm);
                break;
        }

        await SettleAsync().ConfigureAwait(true);
        Guid shown = vm.Room.ActiveRoomId;

        answer.SetResult((OpStatus.Ok, new ConversationRoomItem
        {
            RoomId = room,
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            Title = "Xa",
            LastActivityAtUtc = s_now,
        }));
        await SettleAsync().ConfigureAwait(true);

        Assert.Equal(shown, vm.Room.ActiveRoomId);
        Assert.DoesNotContain(vm.ConversationList.Conversations, c => c.RoomId == room);
    });

    // Something re-arms the clock after the due time and before the tick: the passed time is still acted on.
    [Fact]
    public Task APushBetweenADueTimeAndItsTick_DoesNotLoseTheDueTime() => this.RunAsync(async vm =>
    {
        this.WithTask();
        Show(vm);
        int reads = this._care.Requests.Count;

        this._time.Slept = TimeSpan.FromHours(4);
        this._care.PushDeal(Deal(s_minh, version: 2));
        vm.Navigation.IsInView = false;
        vm.Navigation.IsInView = true;

        Assert.True(this._care.Requests.Count > reads);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    private static ConversationRoomItem Conversation(long seq) => new()
    {
        RoomId = ChannelVmFixture.Room,
        Section = WorkspaceSection.Omnichannel,
        Kind = ConversationKind.ExternalCustomer,
        ExternalChannel = ChannelKind.ZaloPersonal,
        Title = "Lan",
        ChannelContactId = ChannelVmFixture.Contact,
        AssigneeMemberIds = [ChannelSessionFixture.Me],
        LastSeq = seq,
        LastActivityAtUtc = s_now,
    };

    // A push long enough after the last read of the totals that nothing holds the next one back.
    private void Hear(ConversationRoomItem room)
    {
        this._time.Advance(TimeSpan.FromSeconds(5));
        this._session.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(room);
    }

    // Lets a timer that fired run what it posts.
    private static System.Threading.Tasks.Task SettleAsync() => System.Threading.Tasks.Task.Delay(100);

    // The list, whatever the width would choose.
    private static void Show(WorkspaceViewModel vm)
    {
        vm.Customers.ShowListCommand.Execute(null);
        vm.SwitchSectionCommand.Execute(WorkspaceSection.Crm);
    }

    private static void Leave(WorkspaceViewModel vm) => vm.SwitchSectionCommand.Execute(WorkspaceSection.InternalChat);

    private static string[] Names(WorkspaceViewModel vm) => [.. vm.Customers.Rows.Select(static r => r.Name)];

    private static Guid Room(Guid contact) => contact == s_minh ? Guid.Parse("01930000-0000-7000-8000-00000000e202") : ChannelVmFixture.Room;

    private static CustomerDeal Deal(Guid contact, long? amount = null, DealOutcome outcome = DealOutcome.Open, int version = 1)
        => new(new Guid([.. contact.ToByteArray().Reverse()]), contact, FakeCustomerCareClient.New, string.Empty, amount, outcome, DealLostReason.None, null, version);

    private static CustomerTask TaskFor(Guid contact, DateTimeOffset due, int version = 1, Guid member = default, FollowUpKind kind = FollowUpKind.Call, string note = "")
        => new(contact, contact, Room(contact), kind, note, due, version, null) { MemberId = member };

    private static CustomerListEntry Entry(
        string name, Guid contact, long? amount = null, DateTimeOffset? due = null, Guid assignee = default, Guid taskMember = default,
        FollowUpKind kind = FollowUpKind.Call, string note = "")
        => new(
            name,
            Room(contact),
            ChannelKind.ZaloPersonal,
            assignee == Guid.Empty ? [ChannelSessionFixture.Me] : [assignee],
            Deal(contact, amount),
            due is { } at ? TaskFor(contact, at, member: taskMember, kind: kind, note: note) : null,
            new CustomerListKey(contact, due is not null, due?.ToUnixTimeMilliseconds() ?? 0));

    private static async System.Threading.Tasks.Task UntilAsync(Func<bool> done)
    {
        for (int i = 0; i < 500 && !done(); i++)
        {
            await System.Threading.Tasks.Task.Delay(10).ConfigureAwait(true);
        }

        Assert.True(done());
    }

    // The request of the list itself, not the read of today's first customer beside it.
    private CustomerListRequest Listed => this._care.Requests.Last(static r => r.Request.Filter != CustomerListFilter.Today).Request;

    private void Withdraw()
    {
        _ = this._session.OmnichannelPermissions.Returns(OmnichannelPermissionSet.Empty);
        this._session.OmnichannelPermissionsChanged += Raise.Event<Action<OmnichannelPermissionSet>>(OmnichannelPermissionSet.Empty);
    }

    // What the server would answer to each filter of the chips.
    private void ServeByFilter()
        => this._care.Page = (request, _) => new(
            OpStatus.Ok,
            [
                .. this._care.Customers.Where(c => request.Filter switch
                {
                    CustomerListFilter.Overdue => c.Task is { } late && late.DueAtUtc <= this._time.GetUtcNow(),
                    CustomerListFilter.Today => c.Task is { } due && due.DueAtUtc > this._time.GetUtcNow(),
                    CustomerListFilter.WithoutFollowUp => c.Task is null,
                    CustomerListFilter.All or _ => true,
                }),
            ],
            null);

    // FakeTimeProvider that can tell how many timers live, and can let time pass while none fires.
    private sealed class CountingTimeProvider(DateTimeOffset start) : FakeTimeProvider(start)
    {
        private int _live;

        public int Live => _live;

        public TimeSpan Slept { get; set; }

        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + this.Slept;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            _ = Interlocked.Increment(ref _live);
            return new Counted(this, base.CreateTimer(callback, state, dueTime, period));
        }

        private sealed class Counted(CountingTimeProvider owner, ITimer timer) : ITimer
        {
            private int _disposed;

            public bool Change(TimeSpan dueTime, TimeSpan period) => timer.Change(dueTime, period);

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) == 0)
                {
                    _ = Interlocked.Decrement(ref owner._live);
                }

                timer.Dispose();
            }

            public ValueTask DisposeAsync()
            {
                this.Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    // The first customer gets a task for later today.
    private void WithTask(FollowUpKind kind = FollowUpKind.Call, string note = "", Guid member = default)
    {
        this._care.Customers[0] = Entry(
            "Lan", ChannelVmFixture.Contact, due: s_now.AddHours(3), kind: kind, note: note, taskMember: member);
        this._care.Tasks.Add(this._care.Customers[0].Task!);
    }

    // On one thread, as in the app: a continuation or a posted action never runs beside another one.
    private async System.Threading.Tasks.Task RunAsync(
        Func<WorkspaceViewModel, System.Threading.Tasks.Task> test, string[]? permissions = null)
    {
        using SingleThreadContext context = new();
        _ = await context.RunAsync(async () =>
        {
            await this.RunOnThisThreadAsync(test, permissions).ConfigureAwait(true);
            return true;
        }).ConfigureAwait(true);
    }

    private async System.Threading.Tasks.Task RunOnThisThreadAsync(
        Func<WorkspaceViewModel, System.Threading.Tasks.Task> test, string[]? permissions)
    {
        this._care.Customers.Add(Entry("Lan", ChannelVmFixture.Contact));
        this._care.Customers.Add(Entry("Minh", s_minh));
        this._session = ChannelVmFixture.CreateSession(
            OmnichannelPermissionSet.Create(permissions ?? [OmnichannelPermissions.Read, OmnichannelPermissions.Handle]), withConnection: true, withAccess: true);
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
                OpenDealStageId = c.Item1 == ChannelVmFixture.Contact ? this._inboxStage : Guid.Empty,
                AvatarObjectId = c.Item1 == s_minh ? Guid.Empty : s_picture,
                LastSeq = 1,
                // Something unread, so that a conversation that is seen is marked read.
                UnreadCount = c.Item1 == s_minh ? 1 : 0,
                LastActivityAtUtc = s_now,
            }),
            .. this._secondChannel == Guid.Empty ? [] : new[]
            {
                new ConversationRoomItem
                {
                    RoomId = this._secondChannel,
                    Section = WorkspaceSection.Omnichannel,
                    Kind = ConversationKind.ExternalCustomer,
                    ExternalChannel = ChannelKind.FacebookPage,
                    Title = "Lan",
                    ChannelContactId = ChannelVmFixture.Contact,
                    LastActivityAtUtc = s_now.AddDays(-1),
                },
            },
        ];
        _ = this._session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(System.Threading.Tasks.Task.FromResult(rooms));
        _ = this._session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(System.Threading.Tasks.Task.FromResult(rooms));
        _ = this._session.MakeOmnichannelConversationKnownAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(call => System.Threading.Tasks.Task.FromResult(
            rooms.FirstOrDefault(r => r.RoomId == call.Arg<Guid>()) is { } found
                ? (OpStatus.Ok, (ConversationRoomItem?)found)
                : (OpStatus.NotFound, null)));
        _ = this._session.CustomerCareClient.Returns(this._care);
        WorkspaceViewModel vm = new(this._session, new SingleThreadUIDispatcher(), this._loc, new InMemoryFilePickerService(), this._time);
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);

            // What the number on the tab read at the start is not what a test counts.
            this._care.Requests.Clear();
            await test(vm).ConfigureAwait(true);
        }
    }
}
