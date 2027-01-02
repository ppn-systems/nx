// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Socket.Identity.StaffRecords;
using Nx.Web.ViewModels.Screens.StaffRecords;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.StaffRecords;

/// <summary>The page of one person: five tabs, the head, leaving with the lock, errors under their fields.</summary>
public sealed partial class StaffDetailsPageTests
{
    private static readonly string[] s_locker =
        [Read, Manage, AdminPermissions.MemberRead, AdminPermissions.MemberUpdate, AdminPermissions.MemberDisable];

    [Theory]
    [InlineData("personal", "personal")]
    [InlineData("work", "personal")]
    [InlineData("contracts", "contracts")]
    [InlineData("pay", "contracts")]
    [InlineData("history", "history")]
    [InlineData("files", "files")]
    [InlineData("sign-in", "sign-in")]
    [InlineData("sessions", "sign-in")]
    public async Task EveryAddressOfTheOldTabs_OpensTheTabThatHoldsItsPart(string address, string tab)
    {
        DomRenderer page = await this.OpenAsync([Read], address).ConfigureAwait(true);

        List<DomNode> tabs = [.. (await page.ByIdAsync("staff-tabs").ConfigureAwait(true)).All().Where(static n => n.Tag == "button")];
        Assert.Equal(5, tabs.Count);
        Assert.Equal("staff-tab-" + tab, Assert.Single(tabs, static n => n.Attribute("aria-pressed") == "true").Attribute("id"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheHead_SaysWhenSomebodySignedIn_OnlyToWhoeverReadsAccounts(bool reads)
    {
        DomRenderer page = await this.OpenAsync(reads ? s_locker : [Read], "personal").ConfigureAwait(true);

        Assert.Equal(reads, await HasAsync(page, "person-last-seen").ConfigureAwait(true));
        Assert.Equal(reads, await HasAsync(page, "member-actions").ConfigureAwait(true));
    }

    [Fact]
    public async Task Leaving_SavesTheDateFirst_ThenLocksTheAccount()
    {
        List<string> order = [];
        DomRenderer page = await this.OpenLeavingAsync(s_locker, OpStatus.Ok, order).ConfigureAwait(true);
        Assert.False(await IsTickedAsync(page).ConfigureAwait(true));

        await this.SaveLeavingAsync(page).ConfigureAwait(true);

        Assert.Equal(["date", "lock"], order);
        Assert.Contains("Toast_LeavingLocked", this.Toasts);
        Assert.False(await HasAsync(page, "staff-lock-failed").ConfigureAwait(true));
    }

    [Fact]
    public async Task ALockThatFails_IsSaid_AndCanBeTriedAgain()
    {
        List<string> order = [];
        DomRenderer page = await this.OpenLeavingAsync(s_locker, OpStatus.Forbidden, order).ConfigureAwait(true);

        await this.SaveLeavingAsync(page).ConfigureAwait(true);

        Assert.Equal(["date", "lock"], order);
        Assert.NotEqual(0, this._staff[this._person].Leaving.Date);
        Assert.Contains("Staff_Leaving_LockFailed", (await page.ByIdAsync("staff-lock-failed").ConfigureAwait(true)).Text, StringComparison.Ordinal);

        _ = this.Session.Members.SetMemberDisabledAsync(default, default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Ok));
        await page.ClickAsync(await page.ByIdAsync("staff-lock-retry").ConfigureAwait(true)).ConfigureAwait(true);
        await page.Dispatcher.InvokeAsync(static () => Task.Delay(1)).ConfigureAwait(true);

        Assert.False(await HasAsync(page, "staff-lock-failed").ConfigureAwait(true));
    }

    [Fact]
    public async Task ADateThatIsNotSaved_LocksNothing()
    {
        List<string> order = [];
        DomRenderer page = await this.OpenLeavingAsync(s_locker, OpStatus.Ok, order, OpStatus.Conflict).ConfigureAwait(true);

        await this.SaveLeavingAsync(page).ConfigureAwait(true);

        Assert.Equal(["date"], order);
        _ = this.Session.Members.DidNotReceiveWithAnyArgs().SetMemberDisabledAsync(default, default, default);
        Assert.True(await HasAsync(page, "staff-leaving-form").ConfigureAwait(true));
    }

    // The clock of the page says the date; "today" stands for it.
    [Theory]
    [InlineData("today", true)]
    [InlineData("2020-01-31", true)]
    [InlineData("2999-01-31", false)]
    public async Task TheBox_IsTickedByItself_OnlyForADateThatHasCome(string date, bool ticked)
    {
        DomRenderer page = await this.OpenLeavingAsync(s_locker, OpStatus.Ok, []).ConfigureAwait(true);

        await this.PickLeavingDateAsync(page, date).ConfigureAwait(true);

        Assert.Equal(ticked, await IsTickedAsync(page).ConfigureAwait(true));
    }

    [Fact]
    public async Task TheBox_FollowsTheDate_FromThePastToTheFutureAndBack()
    {
        List<string> order = [];
        DomRenderer page = await this.OpenLeavingAsync(s_locker, OpStatus.Ok, order).ConfigureAwait(true);

        foreach ((string date, bool ticked) in new[] { ("2020-01-31", true), ("2999-01-31", false), ("2020-01-31", true), ("2999-01-31", false) })
        {
            await this.PickLeavingDateAsync(page, date).ConfigureAwait(true);
            Assert.Equal(ticked, await IsTickedAsync(page).ConfigureAwait(true));
        }

        await SubmitAsync(page, "staff-leaving-form").ConfigureAwait(true);
        await page.Dispatcher.InvokeAsync(static () => Task.Delay(1)).ConfigureAwait(true);

        Assert.Equal(["date"], order);
    }

    [Theory]
    [InlineData(true, "2999-01-31", new[] { "date", "lock" })]
    [InlineData(false, "2020-01-31", new[] { "date" })]
    public async Task ATickSetByHand_StaysWhenTheDateChanges(bool hand, string date, string[] sent)
    {
        List<string> order = [];
        DomRenderer page = await this.OpenLeavingAsync(s_locker, OpStatus.Ok, order).ConfigureAwait(true);
        await page.RaiseAsync(await page.ByIdAsync("staff-lock-account").ConfigureAwait(true), "onchange", new ChangeEventArgs { Value = hand }).ConfigureAwait(true);

        await this.PickLeavingDateAsync(page, date).ConfigureAwait(true);
        Assert.Equal(hand, await IsTickedAsync(page).ConfigureAwait(true));

        await SubmitAsync(page, "staff-leaving-form").ConfigureAwait(true);
        await page.Dispatcher.InvokeAsync(static () => Task.Delay(1)).ConfigureAwait(true);
        Assert.Equal(sent, order);
    }

    [Fact]
    public async Task ATickTakenAway_LocksNothing()
    {
        List<string> order = [];
        DomRenderer page = await this.OpenLeavingAsync(s_locker, OpStatus.Ok, order).ConfigureAwait(true);
        await page.RaiseAsync(await page.ByIdAsync("staff-lock-account").ConfigureAwait(true), "onchange", new ChangeEventArgs { Value = false }).ConfigureAwait(true);

        await this.SaveLeavingAsync(page).ConfigureAwait(true);

        Assert.Equal(["date"], order);
    }

    [Theory]
    [InlineData(new[] { Read, Manage }, false)]
    [InlineData(new[] { Read, Manage, AdminPermissions.MemberRead, AdminPermissions.MemberUpdate }, false)]
    public async Task WithoutTheRightToLock_TheBoxIsNotThere(string[] nodes, bool there)
    {
        DomRenderer page = await this.OpenAsync(nodes, "history").ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("staff-leaving-edit").ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Equal(there, await HasAsync(page, "staff-lock-account").ConfigureAwait(true));
    }

    [Fact]
    public async Task ARefusedName_StandsUnderItsField_AndTakesTheFocus()
    {
        DomRenderer page = await this.OpenAsync([Read, Manage], "personal").ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("staff-edit").ConfigureAwait(true)).ConfigureAwait(true);
        await page.RaiseAsync(await page.ByIdAsync("sp-name").ConfigureAwait(true), "oninput", new ChangeEventArgs { Value = " " }).ConfigureAwait(true);

        await SubmitAsync(page, "staff-personal-form").ConfigureAwait(true);

        Assert.Equal("Staff_Error_Name", (await page.ByIdAsync("sp-name-error").ConfigureAwait(true)).Text.Trim());
        Assert.Equal("true", (await page.ByIdAsync("sp-name").ConfigureAwait(true)).Attribute("aria-invalid"));
        Assert.Contains(this.Js.Calls, static c => c.Identifier == "nxField.focusInvalid");
        _ = this.Session.StaffRecords.DidNotReceiveWithAnyArgs().SavePersonalAsync(default, default, default!, default);
    }

    [Theory]
    [InlineData("staff-leave-confirm", true)]
    [InlineData(null, false)]
    public async Task LeavingAnEditedForm_IsAskedInADialog_AndOnlyAConfirmationLeaves(string? answer, bool leaves)
    {
        DomRenderer page = await this.OpenAsync([Read, Manage], "personal").ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("staff-edit").ConfigureAwait(true)).ConfigureAwait(true);
        NavigationLock guard = (await page.ComponentAsync<NavigationLock>().ConfigureAwait(true))!;
        LocationChangingContext leaving = new() { TargetLocation = "overview", CancellationToken = CancellationToken.None };
        await page.Dispatcher.InvokeAsync(() => guard.OnBeforeInternalNavigation.InvokeAsync(leaving)).ConfigureAwait(true);

        DomNode button = answer is not null
            ? await page.ByIdAsync(answer).ConfigureAwait(true)
            : (await page.NodesAsync().ConfigureAwait(true)).SelectMany(static n => n.All()).First(static n => n.Attribute("data-dialog-cancel") is not null);
        await page.ClickAsync(button).ConfigureAwait(true);

        Assert.Equal(leaves, this.Navigation.Visited.Contains("overview"));
        Assert.Equal(!leaves, await HasAsync(page, "staff-save").ConfigureAwait(true));
        Assert.False(await HasAsync(page, "staff-leave-confirm").ConfigureAwait(true));
    }

    [Theory]
    [InlineData("act-lock", "lock-confirm")]
    [InlineData("act-roles", "mr-title")]
    [InlineData("act-edit", "ed-name")]
    [InlineData("act-reset", "rs-password")]
    public async Task AnAccountActOfTheHead_OpensItsDialog(string act, string shows)
    {
        DomRenderer page = await this.OpenAsync([.. s_locker, AdminPermissions.RoleAssign], "personal").ConfigureAwait(true);
        Assert.False(await HasAsync(page, shows).ConfigureAwait(true));

        await page.ClickAsync((await page.NodesAsync().ConfigureAwait(true)).SelectMany(static n => n.All()).First(n => n.HasClass(act))).ConfigureAwait(true);

        Assert.True(await HasAsync(page, shows).ConfigureAwait(true));
    }

    [Fact]
    public void TheWayBack_KeepsThePlaceInTheList_AndCarriesNoWords()
    {
        const string From = "members/records/0199/contracts?work=left&list-page=3&list-size=50&list-q=Lan%20Nguyen&list-unit=a+b";

        Assert.Equal("?work=left&page=3&size=50", StaffRoutes.ListAddress(From, "?work=left"));
        Assert.Equal("?work=left&list-page=3&list-size=50", StaffRoutes.KeepPlace(From, "?work=left"));
        Assert.Equal(string.Empty, StaffRoutes.ListAddress("members/records/0199", string.Empty));
    }

    private async Task<DomRenderer> OpenLeavingAsync(string[] nodes, OpStatus lockAnswer, List<string> order, OpStatus dateAnswer = OpStatus.Ok)
    {
        DomRenderer page = await this.OpenAsync(nodes, "history").ConfigureAwait(true);
        _ = this.Session.StaffRecords.SaveLeavingAsync(default, default, default!, default).ReturnsForAnyArgs(call =>
        {
            order.Add("date");
            if (dateAnswer != OpStatus.Ok)
            {
                return Task.FromResult(dateAnswer);
            }

            this._staff.Change(this._person, r => r with { Leaving = call.ArgAt<StaffLeaving>(2), Version = r.Version + 1 });
            return Task.FromResult(OpStatus.Ok);
        });
        _ = this.Session.Members.SetMemberDisabledAsync(default, default, default).ReturnsForAnyArgs(call =>
        {
            order.Add("lock");
            return Task.FromResult(lockAnswer);
        });
        await page.ClickAsync(await page.ByIdAsync("staff-leaving-edit").ConfigureAwait(true)).ConfigureAwait(true);
        return page;
    }

    private static async Task<bool> IsTickedAsync(DomRenderer page)
        => (await page.ByIdAsync("staff-lock-account").ConfigureAwait(true)).Has("checked");

    private async Task PickLeavingDateAsync(DomRenderer page, string date)
    {
        string value = date == "today" ? StaffDates.ToInput(StaffDates.Today(this.Time)) : date;
        await page.RaiseAsync(await page.ByIdAsync("sl-date").ConfigureAwait(true), "onchange", new ChangeEventArgs { Value = value }).ConfigureAwait(true);
    }

    private async Task SaveLeavingAsync(DomRenderer page)
    {
        await page.RaiseAsync(await page.ByIdAsync("sl-date").ConfigureAwait(true), "onchange", new ChangeEventArgs { Value = "2026-03-01" }).ConfigureAwait(true);
        await SubmitAsync(page, "staff-leaving-form").ConfigureAwait(true);
        await page.Dispatcher.InvokeAsync(static () => Task.Delay(1)).ConfigureAwait(true);
    }

    private static async Task SubmitAsync(DomRenderer page, string form)
        => await page.RaiseAsync(await page.ByIdAsync(form).ConfigureAwait(true), "onsubmit", EventArgs.Empty).ConfigureAwait(true);
}
