// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Socket.Identity.Members;
using Nx.Socket.Identity.StaffRecords;
using Nx.Web.Components.People;
using Nx.Web.Components.StaffRecords;
using Nx.Web.Pages.People;
using Nx.Web.Tests.Crm;
using Nx.Web.ViewModels.Screens.StaffRecords;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.StaffRecords;

/// <summary>The tabs of a person on the real pages: who gets which control, and when an opened value leaves the page.</summary>
[SuppressMessage("Usage", "BL0006", Justification = "DomRenderer is a renderer.")]
[SuppressMessage("Reliability", "CA2000", Justification = "The harness disposes every page it rendered.")]
public sealed partial class StaffDetailsPageTests : CrmHarness
{
    private const string Read = AdminPermissions.StaffRecordRead;
    private const string Manage = AdminPermissions.StaffRecordManage;
    private const string Reveal = AdminPermissions.StaffRecordReveal;
    private const string Number = "079000000001";

    private static readonly Guid s_account = Guid.CreateVersion7();

    private FakeStaffRecords _staff = default!;
    private Guid _person;

    /// <summary>The controls of the page, each with the tab that holds it and what a caller needs for it.</summary>
    private static readonly (string Tab, string Control, string Needs)[] s_controls =
    [
        ("personal", "staff-edit", "manage"),
        ("personal", "staff-work-edit", "manage"),
        ("personal", "staff-papers-edit", "manage"),
        ("personal", "reveal-IdNumber", "reveal"),
        ("contracts", "staff-contract-add", "manage"),
        ("pay", "staff-insurance-edit", "manage"),
        ("pay", "staff-pay-add", "manage"),
        ("pay", "reveal-TaxCode", "reveal"),
        ("pay", "reveal-AccountNumber", "reveal"),
        ("pay", "reveal-Salary", "reveal"),
        ("history", "staff-event-add", "manage"),
        ("history", "staff-year-add", "manage"),
        ("history", "staff-leaving-edit", "manage"),
    ];

    public static TheoryData<string[], bool> Callers => new()
    {
        { [Read], false },
        { [Read, Manage], false },
        { [Read, Reveal], false },
        { [Read, Manage, Reveal], false },
        { [Read, Manage, Reveal], true },
    };

    [Theory]
    [MemberData(nameof(Callers))]
    public async Task EveryCaller_GetsExactlyItsControls(string[] nodes, bool admin)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        this.SignsInAsAdmin = admin;
        DomRenderer page = await this.OpenAsync(nodes, "personal").ConfigureAwait(true);

        foreach (string tab in new[] { "personal", "contracts", "pay", "history" })
        {
            await this.GoAsync(page, tab).ConfigureAwait(true);
            foreach ((string _, string control, string needs) in s_controls.Where(c => c.Tab == tab))
            {
                bool expected = needs == "manage" ? nodes.Contains(Manage) : nodes.Contains(Reveal);
                Assert.True(expected == await HasAsync(page, control).ConfigureAwait(true), control + " on " + tab);
            }
        }

        await this.GoAsync(page, "personal").ConfigureAwait(true);
        Assert.Equal(nodes.Contains(Manage) && admin, await HasAsync(page, "staff-delete-ask").ConfigureAwait(true));
        Assert.Equal(nodes.Contains(Manage) && !admin, await HasAsync(page, "staff-delete-admin").ConfigureAwait(true));
        Assert.Contains("Staff_NotEntered", await TextAsync(page).ConfigureAwait(true), StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Callers))]
    public async Task AnAccountWithoutARecord_OpensEveryTab_WithoutMakingOne(string[] nodes, bool admin)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        this.SignsInAsAdmin = admin;
        Guid without = Guid.CreateVersion7();
        DomRenderer page = await this.OpenAsync(nodes, "personal", account: without).ConfigureAwait(true);

        foreach (string tab in new[] { "personal", "contracts", "pay", "history" })
        {
            await this.GoAsync(page, tab, without).ConfigureAwait(true);
            foreach ((string _, string control, string needs) in s_controls.Where(c => c.Tab == tab))
            {
                bool expected = needs == "manage" && nodes.Contains(Manage);
                Assert.True(expected == await HasAsync(page, control).ConfigureAwait(true), control + " on " + tab);
            }
        }

        await this.GoAsync(page, "personal", without).ConfigureAwait(true);
        Assert.False(await HasAsync(page, "staff-delete").ConfigureAwait(true));
        _ = this.Session.StaffRecords.DidNotReceiveWithAnyArgs().EnsureRecordAsync(default, default, default);
    }

    [Theory]
    [MemberData(nameof(Callers))]
    public async Task APersonWithoutAnAccount_HasTheSameControls(string[] nodes, bool admin)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        this.SignsInAsAdmin = admin;
        DomRenderer page = await this.OpenAsync(nodes, "personal", linked: false).ConfigureAwait(true);

        foreach (string tab in new[] { "personal", "contracts", "pay", "history" })
        {
            await this.GoAsync(page, tab).ConfigureAwait(true);
            foreach ((string _, string control, string needs) in s_controls.Where(c => c.Tab == tab))
            {
                bool expected = needs == "manage" ? nodes.Contains(Manage) : nodes.Contains(Reveal);
                Assert.True(expected == await HasAsync(page, control).ConfigureAwait(true), control + " on " + tab);
            }
        }

        await this.GoAsync(page, "personal").ConfigureAwait(true);
        Assert.Equal(nodes.Contains(Manage) && admin, await HasAsync(page, "staff-delete-ask").ConfigureAwait(true));
        Assert.Equal(nodes.Contains(Manage) && !admin, await HasAsync(page, "staff-delete-admin").ConfigureAwait(true));
    }

    [Fact]
    public async Task DeletingAPersonWithoutAnAccount_SaysTheyDisappear()
    {
        this.SignsInAsAdmin = true;
        DomRenderer page = await this.OpenAsync([Read, Manage], "personal", linked: false).ConfigureAwait(true);

        await page.ClickAsync(await page.ByIdAsync("staff-delete-ask").ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Contains("Staff_Delete_Gone", (await page.ByIdAsync("staff-delete-effect").ConfigureAwait(true)).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARankOrARightGainedAndLost_ChangesTheControls()
    {
        DomRenderer page = await this.OpenAsync([Read, Manage], "personal").ConfigureAwait(true);
        Assert.False(await HasAsync(page, "reveal-IdNumber").ConfigureAwait(true));

        await this.PushAsync(page, [Read, Manage, Reveal]).ConfigureAwait(true);
        Assert.True(await HasAsync(page, "reveal-IdNumber").ConfigureAwait(true));

        await this.PushAsync(page, [Read]).ConfigureAwait(true);
        Assert.False(await HasAsync(page, "reveal-IdNumber").ConfigureAwait(true));
        Assert.False(await HasAsync(page, "staff-papers-edit").ConfigureAwait(true));
    }

    [Fact]
    public async Task ARankGainedAndLost_WhileThePageIsOpen_ChangesWhoMayDelete()
    {
        Action<bool>? rank = null;
        DomRenderer page = await this.OpenAsync(
            [Read, Manage], "personal",
            signingIn: () => _ = this.Session.Roles.SubscribeOrganizationAdminChanged(Arg.Do<Action<bool>>(callback => rank = callback)))
            .ConfigureAwait(true);
        Assert.False(await HasAsync(page, "staff-delete-ask").ConfigureAwait(true));

        await page.Dispatcher.InvokeAsync(() => rank!(true)).ConfigureAwait(true);
        await page.Dispatcher.InvokeAsync(static () => Task.Delay(1)).ConfigureAwait(true);
        Assert.True(await HasAsync(page, "staff-delete-ask").ConfigureAwait(true));
        await page.ClickAsync(await page.ByIdAsync("staff-delete-ask").ConfigureAwait(true)).ConfigureAwait(true);

        await page.Dispatcher.InvokeAsync(() => rank!(false)).ConfigureAwait(true);
        await page.Dispatcher.InvokeAsync(static () => Task.Delay(1)).ConfigureAwait(true);
        Assert.False(await HasAsync(page, "staff-delete-ask").ConfigureAwait(true));
        Assert.False(await HasAsync(page, "staff-delete-confirm").ConfigureAwait(true));
        Assert.True(await HasAsync(page, "staff-delete-admin").ConfigureAwait(true));
    }

    [Theory]
    [InlineData("manage")]
    [InlineData("create")]
    [InlineData("rank")]
    public async Task TheSignInForm_IsGone_OnceASignInMayNoLongerBeGiven(string lost)
    {
        this.SignsInAsAdmin = true;
        Action<bool>? rank = null;
        string[] all = [Read, Manage, AdminPermissions.MemberRead, AdminPermissions.MemberCreate];
        DomRenderer page = await this.OpenAsync(
            all, StaffRoutes.SignInTab, linked: false,
            signingIn: () => _ = this.Session.Roles.SubscribeOrganizationAdminChanged(Arg.Do<Action<bool>>(callback => rank = callback)))
            .ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("staff-give-sign-in").ConfigureAwait(true)).ConfigureAwait(true);
        Assert.True(await HasAsync(page, "si-submit").ConfigureAwait(true));

        // The form stays while the rights stay.
        await this.PushAsync(page, [.. all, Reveal]).ConfigureAwait(true);
        Assert.True(await HasAsync(page, "si-submit").ConfigureAwait(true));

        if (lost == "rank")
        {
            await page.Dispatcher.InvokeAsync(() => rank!(false)).ConfigureAwait(true);
            await page.Dispatcher.InvokeAsync(static () => Task.Delay(1)).ConfigureAwait(true);
        }
        else
        {
            string gone = lost == "manage" ? Manage : AdminPermissions.MemberCreate;
            await this.PushAsync(page, [.. all.Where(n => n != gone)]).ConfigureAwait(true);
        }

        Assert.True(await HasAsync(page, "staff-sign-in-closed").ConfigureAwait(true));
        Assert.False(await HasAsync(page, "si-password").ConfigureAwait(true));
        Assert.False(await HasAsync(page, "sign-in-form").ConfigureAwait(true));
        Assert.False(await HasAsync(page, "si-submit").ConfigureAwait(true));
        Assert.False(await HasAsync(page, "staff-give-sign-in").ConfigureAwait(true));
    }

    [Theory]
    [InlineData("tab")]
    [InlineData("hidden")]
    [InlineData("right")]
    [InlineData("offline")]
    [InlineData("form")]
    public async Task AnOpenedValue_LeavesThePage(string way)
    {
        DomRenderer page = await this.OpenAsync([Read, Manage, Reveal], "personal").ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("reveal-IdNumber").ConfigureAwait(true)).ConfigureAwait(true);
        Assert.Equal(Number, (await page.ByIdAsync("secret-IdNumber").ConfigureAwait(true)).Text.Trim());

        // In the text of the page only: in no attribute.
        Assert.DoesNotContain(await page.NodesAsync().ConfigureAwait(true), n => n.Attributes.Values.Any(v => v?.ToString()?.Contains(Number, StringComparison.Ordinal) == true));
        Assert.DoesNotContain(this.Js.Calls, static c => c.Arguments.Contains(Number, StringComparison.Ordinal));
        Assert.DoesNotContain(this.Navigation.Visited, static u => u.Contains(Number, StringComparison.Ordinal));
        Assert.DoesNotContain(this.Toasts, static t => t.Contains(Number, StringComparison.Ordinal));

        switch (way)
        {
            case "tab":
                await this.GoAsync(page, "pay").ConfigureAwait(true);
                await this.GoAsync(page, "personal").ConfigureAwait(true);
                break;
            case "hidden":
                PersonPage person = (await page.ComponentAsync<PersonPage>().ConfigureAwait(true))!;
                await page.Dispatcher.InvokeAsync(person.OnHidden).ConfigureAwait(true);
                break;
            case "right":
                await this.PushAsync(page, [Read, Manage]).ConfigureAwait(true);
                break;
            case "offline":
                bool lost = false;
                this.Admin.Changed += () => lost |= this.Admin.IsOffline;
                _ = this.Session.IsNegotiated.Returns(false);
                for (int i = 0; i < 500 && !lost; i++)
                {
                    this.Time.Advance(TimeSpan.FromSeconds(3));
                    await Task.Delay(2).ConfigureAwait(true);
                }

                Assert.True(lost);
                break;
            default:
                await page.ClickAsync(await page.ByIdAsync("staff-papers-edit").ConfigureAwait(true)).ConfigureAwait(true);
                break;
        }

        await page.Dispatcher.InvokeAsync(static () => Task.Delay(1)).ConfigureAwait(true);
        Assert.DoesNotContain(Number, await TextAsync(page).ConfigureAwait(true), StringComparison.Ordinal);
        _ = this.Session.StaffRecords.ReceivedWithAnyArgs(1).RevealAsync(default, default, default);
    }

    [Fact]
    public async Task LeavingThePage_DropsTheValue_AndStopsListeningToTheBrowser()
    {
        DomRenderer page = await this.OpenAsync([Read, Reveal], "personal").ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("reveal-IdNumber").ConfigureAwait(true)).ConfigureAwait(true);
        Assert.Contains(this.Js.Calls, static c => c.Identifier == "nxVisibility.subscribe");

        await page.DisposeAsync().ConfigureAwait(true);

        Assert.Contains(this.Js.Calls, static c => c.Identifier == "nxVisibility.unsubscribe");
    }

    [Theory]
    [InlineData(StaffProtectionState.NoKey, "Staff_Protection_NoKey")]
    [InlineData(StaffProtectionState.WrongKey, "Staff_Protection_WrongKey")]
    public async Task WithoutProtection_ItSaysSo_AndOffersNoProtectedControl(StaffProtectionState state, string text)
    {
        DomRenderer page = await this.OpenAsync(
            [Read, Manage, Reveal], "personal", arrange: () => this._staff[this._person] = this._staff[this._person] with { Protection = state }).ConfigureAwait(true);

        Assert.Contains(text, await TextAsync(page).ConfigureAwait(true), StringComparison.Ordinal);
        Assert.False(await HasAsync(page, "reveal-IdNumber").ConfigureAwait(true));
        await page.ClickAsync(await page.ByIdAsync("staff-papers-edit").ConfigureAwait(true)).ConfigureAwait(true);
        Assert.True(await HasAsync(page, "sd-place").ConfigureAwait(true));
        Assert.False(await HasAsync(page, "sd-number").ConfigureAwait(true));
        Assert.False(await HasAsync(page, "sd-number-Set").ConfigureAwait(true));
    }

    [Fact]
    public async Task OneSalaryThatCannotBeRead_IsMarkedInItsRow()
    {
        Guid broken = Guid.Empty;
        DomRenderer page = await this.OpenAsync(
            [Read, Reveal], "pay", arrange: () => broken = this._staff.EnterSalary(this._person, 8_000_000, 20250101)).ConfigureAwait(true);
        _ = this._staff.Unreadable.Add(broken);

        await page.ClickAsync(await page.ByIdAsync("reveal-Salary").ConfigureAwait(true)).ConfigureAwait(true);

        string table = (await page.ByIdAsync("staff-pay").ConfigureAwait(true)).Text;
        Assert.Contains("Staff_Salary_Unreadable", table, StringComparison.Ordinal);
        Assert.Contains(12_000_000L.ToString("N0", System.Globalization.CultureInfo.CurrentCulture), table, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AProtectedInput_StartsEmpty_AndHasNoName()
    {
        DomRenderer page = await this.OpenAsync([Read, Manage, Reveal], "personal").ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("reveal-IdNumber").ConfigureAwait(true)).ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("staff-papers-edit").ConfigureAwait(true)).ConfigureAwait(true);

        Assert.False(await HasAsync(page, "sd-number").ConfigureAwait(true));
        await ChooseChangeAsync(page).ConfigureAwait(true);
        DomNode input = await page.ByIdAsync("sd-number").ConfigureAwait(true);
        Assert.Equal((string.Empty, "off", null), (input.Attribute("value") ?? string.Empty, input.Attribute("autocomplete"), input.Attribute("name")));
        await page.RaiseAsync(input, "oninput", new ChangeEventArgs { Value = "123456" }).ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("staff-cancel").ConfigureAwait(true)).ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("staff-papers-edit").ConfigureAwait(true)).ConfigureAwait(true);
        await ChooseChangeAsync(page).ConfigureAwait(true);

        Assert.Equal(string.Empty, (await page.ByIdAsync("sd-number").ConfigureAwait(true)).Attribute("value") ?? string.Empty);
    }

    [Theory]
    [InlineData("staff-papers-edit", "personal")]
    [InlineData("staff-insurance-edit", "pay")]
    [InlineData("staff-leaving-edit", "history")]
    [InlineData("staff-contract-add", "contracts")]
    [InlineData("staff-pay-add", "pay")]
    [InlineData("staff-event-add", "history")]
    [InlineData("staff-year-add", "history")]
    public async Task LeavingAnOpenForm_AsksFirst_AndSigningOutDropsIt(string control, string tab)
    {
        DomRenderer page = await this.OpenAsync([Read, Manage], tab).ConfigureAwait(true);

        await page.ClickAsync(await page.ByIdAsync(control).ConfigureAwait(true)).ConfigureAwait(true);

        PersonPage person = (await page.ComponentAsync<PersonPage>().ConfigureAwait(true))!;
        Assert.True(Unfinished(person));
        NavigationLock guard = (await page.ComponentAsync<NavigationLock>().ConfigureAwait(true))!;
        LocationChangingContext leaving = new() { TargetLocation = "overview", CancellationToken = CancellationToken.None };
        await page.Dispatcher.InvokeAsync(() => guard.OnBeforeInternalNavigation.InvokeAsync(leaving)).ConfigureAwait(true);
        Assert.True(await HasAsync(page, "staff-leave-confirm").ConfigureAwait(true));
        await page.Dispatcher.InvokeAsync(() => this.Admin.SignOutAsync()).ConfigureAwait(true);
        await page.Dispatcher.InvokeAsync(static () => Task.Delay(1)).ConfigureAwait(true);
        Assert.False(await HasAsync(page, "staff-save").ConfigureAwait(true));
        Assert.False(await HasAsync(page, "sr-save").ConfigureAwait(true));
    }

    [Fact]
    public async Task ALeavingForm_OfSomebodyWhoSignsIn_SaysTheAccountStaysOpen_AndLinksToTheSignInTab()
    {
        DomRenderer page = await this.OpenAsync([Read, Manage, AdminPermissions.MemberRead, AdminPermissions.MemberUpdate], "history").ConfigureAwait(true);

        await page.ClickAsync(await page.ByIdAsync("staff-leaving-edit").ConfigureAwait(true)).ConfigureAwait(true);

        DomNode notice = await page.ByIdAsync("staff-account-open").ConfigureAwait(true);
        Assert.Contains("/sign-in", Assert.Single(notice.All(), static n => n.Tag == "a").Attribute("href"), StringComparison.Ordinal);
        Assert.DoesNotContain(this.Session.Members.ReceivedCalls(), static c => !c.GetMethodInfo().Name.StartsWith("List", StringComparison.Ordinal));
    }

    [Fact]
    public async Task EveryMissingItem_LinksToTheTabThatHoldsIt()
    {
        StaffMissingFields all = Enum.GetValues<StaffMissingFields>().Aggregate(static (a, b) => a | b);
        DomRenderer page = await this.OpenAsync(
            [Read], "personal", arrange: () => this._staff[this._person] = this._staff[this._person] with { Missing = all }).ConfigureAwait(true);

        // Four are named; the rest open in place.
        DomNode line = await page.ByIdAsync("staff-missing-data").ConfigureAwait(true);
        Assert.Equal(4, line.All().Count(static n => n.Tag == "a"));
        await page.ClickAsync(await page.ByIdAsync("staff-missing-more").ConfigureAwait(true)).ConfigureAwait(true);
        line = await page.ByIdAsync("staff-missing-data").ConfigureAwait(true);
        List<DomNode> links = [.. line.All().Where(static n => n.Tag == "a")];
        Dictionary<string, string> tabs = links.ToDictionary(static n => n.Text.Trim(), static n => n.Attribute("href")!);

        Assert.Equal(StaffMissing.Items(all).Count, links.Count);
        Assert.Contains("/contracts", tabs["Staff_Missing_Contract"], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADeletion_NamesThePerson_SaysWhatStays_AndLeadsBackToTheList(bool locked)
    {
        this.SignsInAsAdmin = true;
        DomRenderer page = await this.OpenAsync(
            [Read, Manage, AdminPermissions.MemberRead, AdminPermissions.MemberUpdate], "personal", locked: locked).ConfigureAwait(true);

        await page.ClickAsync(await page.ByIdAsync("staff-delete-ask").ConfigureAwait(true)).ConfigureAwait(true);
        string effect = (await page.ByIdAsync("staff-delete-effect").ConfigureAwait(true)).Text;
        Assert.Contains(locked ? "Staff_Delete_Stays" : "Staff_Delete_StaysSignIn", effect, StringComparison.Ordinal);
        await page.ClickAsync(await page.ByIdAsync("staff-delete-confirm").ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Empty(this._staff.Records);
        Assert.Contains("members", this.Navigation.Visited);
        Assert.Contains("Toast_PersonDetailsDeleted", this.Toasts);
    }

    [Theory]
    [InlineData(0, 0, "Staff_Delete_NoLeaving")]
    [InlineData(20260101, 0, "Staff_Delete_NoTerm")]
    [InlineData(20260101, 24, "Staff_Delete_Term")]
    public async Task ADeletionNotYetAllowed_SaysWhy(int left, int months, string why)
    {
        this.SignsInAsAdmin = true;
        DomRenderer page = await this.OpenAsync(
            [Read, Manage], "personal",
            arrange: () =>
            {
                this._staff.Retention = months;
                this._staff[this._person] = this._staff[this._person] with { RetentionOver = false, RemovableAsMistake = false, Leaving = new StaffLeaving(left) };
            }).ConfigureAwait(true);

        Assert.False(await HasAsync(page, "staff-delete-ask").ConfigureAwait(true));
        Assert.Contains(why, (await page.ByIdAsync("staff-delete-why").ConfigureAwait(true)).Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("members?retention=over", true)]
    [InlineData("members?retention=over&work=working", false)]
    public async Task TheRetentionFilter_AsksForThoseWhoseTermIsOver(string? address, bool over)
    {
        await this.SignInAsync([Read], address ?? "members").ConfigureAwait(true);
        this.Fake([Read]);
        _ = await this.RenderAsync<Members>().ConfigureAwait(true);

        _ = this.Session.StaffRecords.Received().ListPeopleAsync(
            Arg.Is<PeopleQuery>(q => q.RetentionOverOnly == over && (!over || q.Employment == StaffEmploymentFilter.All)), Arg.Any<CancellationToken>());
    }

    [Theory]
    [MemberData(nameof(Callers))]
    public async Task TheTerm_IsShownToReaders_AndChangedByManagingAdministratorsOnly(string[] nodes, bool admin)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        bool changes = admin && nodes.Contains(Manage);
        this.SignsInAsAdmin = admin;
        await this.SignInAsync(nodes, "members").ConfigureAwait(true);
        this.Fake(nodes);
        DomRenderer page = await this.RenderAsync<Members>().ConfigureAwait(true);

        // The sentence is behind an entry of the page's menu; every reader of records has it.
        Assert.False(await HasAsync(page, "staff-retention").ConfigureAwait(true));
        await page.ClickAsync(await page.ByIdAsync("members-retention").ConfigureAwait(true)).ConfigureAwait(true);

        Assert.True(await HasAsync(page, "staff-retention").ConfigureAwait(true));
        Assert.Equal(changes, await HasAsync(page, "rt-months").ConfigureAwait(true));
        Assert.Equal(changes, await HasAsync(page, "rt-save").ConfigureAwait(true));
        if (changes)
        {
            Assert.Equal(string.Empty, (await page.ByIdAsync("rt-months").ConfigureAwait(true)).Attribute("value") ?? string.Empty);
            await page.RaiseAsync(await page.ByIdAsync("rt-months").ConfigureAwait(true), "oninput", new ChangeEventArgs { Value = "36" }).ConfigureAwait(true);
            DomNode form = (await page.FindAsync(static n => n.Tag == "form" && n.Attribute("aria-labelledby") == "rt-title").ConfigureAwait(true))!;
            await page.RaiseAsync(form, "onsubmit", EventArgs.Empty).ConfigureAwait(true);
            Assert.Equal(36, this._staff.Retention);
        }
    }

    private static async Task ChooseChangeAsync(DomRenderer page)
        => await page.RaiseAsync(await page.ByIdAsync("sd-number-Set").ConfigureAwait(true), "onchange", new ChangeEventArgs()).ConfigureAwait(true);

    private static bool Unfinished(PersonPage page)
        => (bool)typeof(PersonPage).GetProperty("HasUnfinishedWork", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(page)!;

    private static async Task<bool> HasAsync(DomRenderer page, string id)
        => await page.FindAsync(n => n.Attribute("id") == id).ConfigureAwait(true) is not null;

    private static async Task<string> TextAsync(DomRenderer page)
        => (await page.NodesAsync().ConfigureAwait(true))[0].Text;

    private async Task PushAsync(DomRenderer page, string[] nodes)
    {
        await page.Dispatcher.InvokeAsync(() => this.Data.PushPermissions!(nodes)).ConfigureAwait(true);
        await page.Dispatcher.InvokeAsync(static () => Task.Delay(1)).ConfigureAwait(true);
    }

    private Task GoAsync(DomRenderer page, string tab, Guid account = default)
        => page.SetAsync(Parameters(tab, account, this._person));

    private static Dictionary<string, object?> Parameters(string tab, Guid account, Guid person)
        => new()
        {
            [nameof(PersonPage.RecordId)] = account == Guid.Empty ? person : Guid.Empty,
            [nameof(PersonPage.AccountId)] = account,
            [nameof(PersonPage.TabKey)] = tab == "personal" ? null : tab,
        };

    private void Fake(string[] nodes, bool locked = false, bool linked = true)
    {
        this._staff = new FakeStaffRecords(this.Session.StaffRecords) { Administers = nodes.Contains(AdminPermissions.MemberUpdate) };
        this._person = this._staff.Add("Lan Nguyen", linked ? s_account : default, linked ? "Lan" : string.Empty).RecordId;
        this._staff[this._person] = this._staff[this._person] with { RetentionOver = true };
        IReadOnlyList<AdminMemberSnapshot> accounts =
            [new(s_account, "Lan", "lan@acme.test", locked ? MemberStatus.Disabled : MemberStatus.Active, false, [], 0, 1, 0)];
        this._staff.Accounts.AddRange(accounts);
        _ = this.Session.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, accounts)));
    }

    private async Task<DomRenderer> OpenAsync(
        string[] nodes, string tab, Guid account = default, bool linked = true, bool locked = false, Action? arrange = null, Action? signingIn = null)
    {
        await this.SignInAsync(nodes, "members", _ => signingIn?.Invoke()).ConfigureAwait(true);
        this.Fake(nodes, locked, linked);
        if (account != Guid.Empty)
        {
            this._staff.Accounts.Add(new AdminMemberSnapshot(account, "Minh", "minh@acme.test", MemberStatus.Active, false, [], 0, 1, 0));
        }
        else
        {
            this._staff.Enter(this._person, StaffProtectedField.IdNumber, Number);
            this._staff.Enter(this._person, StaffProtectedField.TaxCode, "8000000001");
            this._staff.Enter(this._person, StaffProtectedField.AccountNumber, "0011000000001");
            _ = this._staff.EnterSalary(this._person, 12_000_000);
            this._staff.Change(this._person, static r => r with { RetentionOver = true });
        }

        arrange?.Invoke();
        return await this.RenderAsync<PersonPage>(Parameters(tab, account, this._person)).ConfigureAwait(true);
    }
}
