// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace.Profile;
using Xunit;

namespace Nx.UI.Tests.Profile;

/// <summary>Saving a profile sends the birthday the member has, chose or removed, never one of the form's own.</summary>
public sealed class ProfileBirthdayTests
{
    [SingleThreadFact]
    public async Task NameOnlySave_OfAMemberWithoutABirthday_SendsNone()
    {
        ProfileServer server = new();
        ProfileDialogViewModel vm = await server.OpenOwnAsync().ConfigureAwait(true);

        vm.BeginEditCommand.Execute(null);
        Assert.Null(vm.Form.SelectedBirthDay);
        Assert.Null(vm.Form.SelectedBirthMonth);
        Assert.Null(vm.Form.SelectedBirthYear);
        vm.Form.EditDisplayName = "Renamed";
        await vm.Changes.SaveEditCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal("Renamed", server.Stored.DisplayName);
        Assert.Equal((0, 0, 0), server.Birthday);
    }

    [SingleThreadTheory]
    [InlineData(1900)]
    [InlineData(1948)]
    [InlineData(2024)]
    [InlineData(2090)]
    public async Task NameOnlySave_KeepsTheStoredBirthday_WhateverItsYear(int year)
    {
        ProfileServer server = new((29, 2, (short)year));
        if (!DateTime.IsLeapYear(year))
        {
            server = new((28, 2, (short)year));
        }

        (int, int, int) stored = server.Birthday;
        ProfileDialogViewModel vm = await server.OpenOwnAsync().ConfigureAwait(true);

        vm.BeginEditCommand.Execute(null);
        Assert.Equal(year, vm.Form.SelectedBirthYear);
        Assert.Contains(year, vm.Form.YearOptions);
        vm.Form.EditDisplayName = "Renamed";
        await vm.Changes.SaveEditCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(stored, server.Birthday);
    }

    [SingleThreadFact]
    public async Task YearsOffered_RunFromTheCurrentOneBack()
    {
        ProfileServer server = new();
        ProfileDialogViewModel vm = await server.OpenOwnAsync().ConfigureAwait(true);
        server.Time.Advance(TimeSpan.FromDays(400));

        vm.BeginEditCommand.Execute(null);

        Assert.Equal(2028, vm.Form.YearOptions[0]);
        Assert.Equal(1900, vm.Form.YearOptions[^1]);
        Assert.Equal(129, vm.Form.YearOptions.Count);
    }

    [SingleThreadTheory]
    [InlineData(12, null, null)]
    [InlineData(null, 6, 1990)]
    [InlineData(12, 6, null)]
    [InlineData(31, 4, 1990)]
    [InlineData(29, 2, 1990)]
    public async Task APartialOrImpossibleDate_IsNotSent_AndTheFormSaysSo(int? day, int? month, int? year)
    {
        ProfileServer server = new();
        ProfileDialogViewModel vm = await server.OpenOwnAsync().ConfigureAwait(true);
        vm.BeginEditCommand.Execute(null);
        vm.Form.SelectedBirthDay = day;
        vm.Form.SelectedBirthMonth = month;
        vm.Form.SelectedBirthYear = year;

        await vm.Changes.SaveEditCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(0, server.Updates);
        Assert.True(vm.IsEditing);
        Assert.Equal(vm.L.ProfileBirthdayInvalid, vm.Notice.Text);
        Assert.Equal(day, vm.Form.SelectedBirthDay);
    }

    [SingleThreadFact]
    public async Task RemovingAStoredBirthday_SendsNone()
    {
        ProfileServer server = new((5, 7, 1991));
        ProfileDialogViewModel vm = await server.OpenOwnAsync().ConfigureAwait(true);
        vm.BeginEditCommand.Execute(null);

        vm.Form.RemoveBirthdayCommand.Execute(null);
        await vm.Changes.SaveEditCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal((0, 0, 0), server.Birthday);
        Assert.False(vm.IsEditing);
    }

    [SingleThreadFact]
    public async Task ABirthdayChosenInFull_IsSent()
    {
        ProfileServer server = new();
        ProfileDialogViewModel vm = await server.OpenOwnAsync().ConfigureAwait(true);
        vm.BeginEditCommand.Execute(null);
        vm.Form.SelectedBirthDay = 29;
        vm.Form.SelectedBirthMonth = 2;
        vm.Form.SelectedBirthYear = 1992;

        await vm.Changes.SaveEditCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal((29, 2, 1992), server.Birthday);
    }
}
