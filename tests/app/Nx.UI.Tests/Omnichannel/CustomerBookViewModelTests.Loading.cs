// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Common;
using Nx.UI.ViewModels.Workspace.Customers;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

/// <summary>What stands on screen while the book is read.</summary>
public sealed partial class CustomerBookViewModelTests
{
    [Fact]
    public Task AnotherQuestion_KeepsTheOldRows_ThenThePlaceholder_ThenTheAnswer() => this.RunAsync(async vm =>
    {
        this.Show(vm);
        CustomerBookRowViewModel old = vm.CustomerBook.Rows[0];
        TaskCompletionSource hold = new();
        this._book.HoldPage = hold;
        this._book.Page = (_, _) => new(OpStatus.Ok, [Minh], null, 1);

        vm.CustomerBook.PhoneChoices[1].SelectCommand.Execute(null);
        vm.CustomerBook.OpenCommand.Execute(old);

        Assert.False(vm.Customers.Record.IsOpen);
        Assert.Empty(vm.CustomerBook.Rows);
        Assert.Equal(["Lan", "Minh"], vm.CustomerBook.Screen.Shown.Select(static r => r.Name));
        Assert.True(vm.CustomerBook.Screen.IsOld);
        Assert.False(vm.CustomerBook.IsLoading);

        this._time.Advance(LoadingPlaceholder.ShowDelay);

        Assert.True(vm.CustomerBook.IsLoading);
        Assert.False(vm.CustomerBook.Screen.IsOld);
        Assert.False(vm.CustomerBook.IsNothingFound);

        hold.SetResult();
        await Task.Yield();
        this._time.Advance(LoadingPlaceholder.MinimumShown);

        Assert.False(vm.CustomerBook.IsLoading);
        Assert.Equal(["Minh"], vm.CustomerBook.Screen.Shown.Select(static r => r.Name));
    });

    [Fact]
    public Task ARefusedQuestion_LeavesNoOldRow() => this.RunAsync(async vm =>
    {
        this.Show(vm);
        this._book.Status = OpStatus.Forbidden;

        vm.CustomerBook.PhoneChoices[1].SelectCommand.Execute(null);

        Assert.True(vm.CustomerBook.IsRefused);
        Assert.Empty(vm.CustomerBook.Screen.Shown);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task NamesThatArriveLate_AreDropped_AndAskedAgain(bool closed) => this.RunAsync(async vm =>
    {
        TaskCompletionSource hold = new();
        this._care.HoldNames = hold;
        this.Show(vm);
        CustomerBookRowViewModel minh = vm.CustomerBook.Rows[1];
        this._care.Names[s_colleague] = "Tên mới";

        if (closed)
        {
            vm.SwitchSectionCommand.Execute(WorkspaceSection.InternalChat);
        }
        else
        {
            vm.CustomerBook.PhoneChoices[1].SelectCommand.Execute(null);
        }

        hold.SetResult();
        await Task.Yield();

        if (closed)
        {
            Assert.Empty(minh.PersonText);
            vm.SwitchSectionCommand.Execute(WorkspaceSection.Crm);
        }

        Assert.Equal("Tên mới", vm.CustomerBook.Rows[1].PersonText);
    });

    [Fact]
    public Task FromTheFirstLetterOfASearch_TheOldRowsAreOnlyToBeLookedAt() => this.RunAsync(async vm =>
    {
        this.Show(vm);
        CustomerBookRowViewModel old = vm.CustomerBook.Rows[0];
        this._book.Page = (_, _) => new(OpStatus.Ok, [Minh], null, 1);

        vm.CustomerBook.SearchText = "Mi";
        vm.CustomerBook.OpenCommand.Execute(old);

        Assert.False(vm.Customers.Record.IsOpen);
        Assert.Empty(vm.CustomerBook.Rows);
        Assert.True(vm.CustomerBook.Screen.IsOld);
        Assert.Equal(["Lan", "Minh"], vm.CustomerBook.Screen.Shown.Select(static r => r.Name));
        Assert.False(vm.CustomerBook.IsNothingFound);

        this._time.Advance(TimeSpan.FromMilliseconds(300));
        await Task.Yield();

        Assert.False(vm.CustomerBook.Screen.IsOld);
        Assert.Equal(["Minh"], vm.CustomerBook.Screen.Shown.Select(static r => r.Name));
    });
}
