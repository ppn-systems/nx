// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.ViewModels.Common;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Customers;
using Xunit;

namespace Nx.UI.Tests.Omnichannel.Customers;

/// <summary>What stands on screen while the customers are read.</summary>
public sealed partial class CustomerListViewModelTests
{
    [Theory]
    [InlineData(199, false)]
    [InlineData(200, true)]
    public Task AnotherFilter_KeepsTheOldRowsUntilTheAnswerOrThePlaceholder(int wait, bool skeleton) => this.RunAsync(async vm =>
    {
        Show(vm);
        TaskCompletionSource hold = this.ChooseSlowChip(vm, ["Hoa"]);
        List<(int Shown, bool Skeleton)> seen = Watch(vm.Customers.List.Screen);

        Assert.Empty(vm.Customers.Rows);
        Assert.Equal(["Lan", "Minh"], OnScreen(vm));
        Assert.True(vm.Customers.List.Screen.IsOld);

        this._time.Advance(TimeSpan.FromMilliseconds(wait));

        Assert.Equal(skeleton, vm.Customers.List.Screen.IsSkeleton);
        Assert.Equal(skeleton, vm.Customers.IsLoading);
        Assert.Equal(!skeleton, vm.Customers.List.Screen.IsOld);

        hold.SetResult();
        await Task.Yield();

        // A shown placeholder stays its time, and holds the answer back meanwhile.
        Assert.Equal(skeleton, vm.Customers.List.Screen.IsSkeleton);
        this._time.Advance(LoadingPlaceholder.MinimumShown);

        Assert.False(vm.Customers.List.Screen.IsSkeleton);
        Assert.Equal(["Hoa"], OnScreen(vm));
        Assert.Equal(skeleton, seen.Any(static s => s.Skeleton));
        Assert.DoesNotContain(seen, static s => !s.Skeleton && s.Shown == 0);
    });

    [Fact]
    public Task ARefusedFilter_ShowsTheFailureAndNoOldRow() => this.RunAsync(async vm =>
    {
        Show(vm);
        this._care.ListStatus = OpStatus.Forbidden;
        TaskCompletionSource hold = new();
        this._care.HoldList = hold;

        vm.Customers.ChooseChipCommand.Execute(vm.Customers.Chips[1]);
        hold.SetResult();
        await Task.Yield();
        this._time.Advance(TimeSpan.FromSeconds(1));

        Assert.True(vm.Customers.IsRefused);
        Assert.Empty(OnScreen(vm));
        Assert.False(vm.Customers.List.Screen.IsSkeleton);
    });

    [Fact]
    public Task AnOldRow_IsNotActedOn_AndAPushDoesNotBringItBack() => this.RunAsync(async vm =>
    {
        this.WithTask();
        Show(vm);
        CustomerRowViewModel old = vm.Customers.Rows[0];
        TaskCompletionSource hold = this.ChooseSlowChip(vm, ["Hoa"]);
        int calls = this._care.Calls.Count;

        vm.Customers.OpenCommand.Execute(old);
        await vm.Customers.FinishCommand.ExecuteAsync(old).ConfigureAwait(true);
        await vm.Customers.MoveToCommand.ExecuteAsync(new DealMoveRequest(old, FakeCustomerCareClient.Quoting)).ConfigureAwait(true);
        vm.Customers.RescheduleCommand.Execute(old);
        this._care.PushDeal(Deal(ChannelVmFixture.Contact, version: 2));

        Assert.False(vm.Customers.Record.IsOpen);
        Assert.False(vm.Customers.TaskForm.IsOpen);
        Assert.DoesNotContain(this._care.Calls.Skip(calls), static c => !c.StartsWith("names", StringComparison.Ordinal));
        Assert.Empty(vm.Customers.Rows);

        hold.SetResult();
        await Task.Yield();

        Assert.Equal(["Hoa"], Names(vm));
    });

    [Fact]
    public Task TheAnswerOfAnOlderFilter_ChangesNothingOnScreen() => this.RunAsync(async vm =>
    {
        Show(vm);
        TaskCompletionSource older = this.ChooseSlowChip(vm, ["Cũ"]);
        this._care.Customers.Clear();
        this._care.Customers.Add(Entry("Hoa", s_gone));
        TaskCompletionSource newer = new();
        this._care.HoldList = newer;
        vm.Customers.ChooseChipCommand.Execute(vm.Customers.Chips[0]);

        older.SetResult();
        await Task.Yield();

        Assert.Equal(["Lan", "Minh"], OnScreen(vm));
        Assert.Empty(vm.Customers.Rows);

        newer.SetResult();
        await Task.Yield();

        Assert.Equal(["Hoa"], OnScreen(vm));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task TheLockAndLeavingTheSection_DropOldRowsAtOnce(bool locked) => this.RunAsync(async vm =>
    {
        Show(vm);
        _ = this.ChooseSlowChip(vm, ["Hoa"]);

        if (locked)
        {
            vm.SetCustomerBookLocked(true);
        }
        else
        {
            Leave(vm);
        }

        Assert.Empty(OnScreen(vm));
        Assert.False(vm.Customers.List.Screen.IsOld);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task OneSlowColumn_DoesNotHideTheOthers() => this.RunAsync(async vm =>
    {
        Guid third = Guid.Parse("01930000-0000-7000-8000-00000000d003");
        this._care.PushStages([.. this._care.Stages, new(third, "Chốt", 0xFF64748B, 2, false)]);
        this._care.Page = (request, _) => new(
            OpStatus.Ok, request.StageId == FakeCustomerCareClient.New ? [Entry("Lan", ChannelVmFixture.Contact) with { Deal = Deal(ChannelVmFixture.Contact) }] : [], null);
        TaskCompletionSource hold = new();
        this._care.HoldList = hold;
        vm.Customers.ShowBoardCommand.Execute(null);
        vm.SwitchSectionCommand.Execute(WorkspaceSection.Crm);
        CustomerColumnViewModel[] columns = [.. vm.Customers.Columns];
        Assert.Equal(3, columns.Length);

        this._time.Advance(LoadingPlaceholder.ShowDelay);

        Assert.Equal([true, false, false], columns.Select(static c => c.Screen.IsSkeleton));
        Assert.True(vm.Customers.IsLoading);
        Assert.False(columns[1].Screen.IsSkeleton || columns[2].Screen.IsSkeleton);

        hold.SetResult();
        await Task.Yield();
        this._time.Advance(LoadingPlaceholder.MinimumShown);

        Assert.False(columns[0].Screen.IsSkeleton);
        Assert.False(vm.Customers.IsLoading);
        Assert.Equal("Lan", Assert.Single(columns[0].Screen.Shown).Name);
    });

    [Fact]
    public Task TheCareCard_AsksForDealsAndTasksAtOnce() => this.RunAsync(async vm =>
    {
        Show(vm);
        TaskCompletionSource deals = new();
        TaskCompletionSource tasks = new();
        this._care.HoldLoad = deals;
        this._care.HoldTasks = tasks;
        int reads = this._care.TaskReads;
        int calls = this._care.Calls.Count;

        vm.Customers.OpenCommand.Execute(vm.Customers.Rows[1]);

        Assert.Contains($"deals {s_minh}", this._care.Calls.Skip(calls));
        Assert.Equal(reads + 1, this._care.TaskReads);
        Assert.True(vm.CustomerCare.IsHoldingLayout);

        tasks.SetResult();
        await Task.Yield();
        Assert.False(vm.CustomerCare.IsLoaded);

        deals.SetResult();
        await Task.Yield();
        Assert.True(vm.CustomerCare.IsLoaded);
        Assert.False(vm.CustomerCare.IsHoldingLayout);
    });

    [Fact]
    public Task AReadUnderWayAtTheLock_PutsNoRowBehindIt_AndIsAskedAgain() => this.RunAsync(async vm =>
    {
        Show(vm);
        TaskCompletionSource hold = this.ChooseSlowChip(vm, ["Hoa"]);

        vm.SetCustomerBookLocked(true);
        hold.SetResult();
        await Task.Yield();

        Assert.Empty(OnScreen(vm));

        vm.SetCustomerBookLocked(false);
        await Task.Yield();
        this._time.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(["Hoa"], OnScreen(vm));
    });

    [Fact]
    public Task ANameAnsweredAfterTheRightWent_IsNotKept_AndIsAskedAgain() => this.RunAsync(async vm =>
    {
        TaskCompletionSource hold = new();
        this._care.HoldNames = hold;
        this._care.Customers.Clear();
        this._care.Customers.Add(Entry("Lan", ChannelVmFixture.Contact, assignee: s_colleague));
        this._care.Names[s_colleague] = "Tên cũ";
        Show(vm);

        this.Withdraw();
        hold.SetResult();
        await Task.Yield();
        this._care.Names[s_colleague] = "Tên mới";
        OmnichannelPermissionSet again = OmnichannelPermissionSet.Create([OmnichannelPermissions.Read, OmnichannelPermissions.Handle]);
        _ = this._session.OmnichannelPermissions.Returns(again);
        this._session.OmnichannelPermissionsChanged += Raise.Event<Action<OmnichannelPermissionSet>>(again);
        Show(vm);
        await Task.Yield();

        Assert.Equal(2, this._care.Calls.Count(static c => c.StartsWith("names ", StringComparison.Ordinal)));
        Assert.EndsWith("Giao cho Tên mới", Assert.Single(vm.Customers.Rows).AccessibleName, StringComparison.Ordinal);
    });

    private static string[] OnScreen(WorkspaceViewModel vm) => [.. vm.Customers.List.Screen.Shown.Select(static r => r.Name)];

    // Every state the screen goes through: how many rows it shows, and whether the placeholder stands.
    private static List<(int Shown, bool Skeleton)> Watch(CustomerRowsScreen<CustomerRowViewModel> screen)
    {
        List<(int, bool)> seen = [];
        screen.PropertyChanged += (_, _) => seen.Add((screen.Shown.Count, screen.IsSkeleton));
        return seen;
    }

    // Another chip whose answer waits for the test.
    private TaskCompletionSource ChooseSlowChip(WorkspaceViewModel vm, string[] answer)
    {
        this._care.Customers.Clear();
        this._care.Customers.AddRange(answer.Select(n => Entry(n, s_gone)));
        TaskCompletionSource hold = new();
        this._care.HoldList = hold;
        vm.Customers.ChooseChipCommand.Execute(vm.Customers.Chips[3]);
        return hold;
    }
}
