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
using NSubstitute.Extensions;
using Nx.Contracts.Common;
using Nx.Web.ViewModels.Session;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.People;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Socket.Identity.Members;
using Nx.Socket.Identity.StaffRecords;
using Nx.Web.Pages.People;
using Nx.Web.Tests.Crm;
using Nx.Web.Tests.StaffRecords;
using Nx.Web.ViewModels.Screens.People;
using Xunit;

namespace Nx.Web.Tests.People;

/// <summary>The one numbered list of people: its cells, its selection and what it asks. Without resources a text is its key.</summary>
[SuppressMessage("Reliability", "CA2000", Justification = "The harness disposes every page it rendered.")]
public sealed class PeopleListPageTests : CrmHarness
{
    private static readonly string[] s_accounts =
    [
        AdminPermissions.MemberRead, AdminPermissions.MemberUpdate, AdminPermissions.MemberDisable, AdminPermissions.RoleRead, "chat.message.post",
    ];

    private FakeStaffRecords _staff = default!;

    [Fact]
    public async Task TheRoleCell_NamesTheHighestRole_CountsTheRest_AndTellsAScreenReaderAll()
    {
        DomRenderer page = await this.OpenAsync(s_accounts, staff =>
        {
            staff.Accounts.Add(Account("Lan", "member", "cashier", "lead"));
            staff.Accounts.Add(Account("Minh", "member"));
        }).ConfigureAwait(true);

        List<DomNode> cells = [.. (await page.NodesAsync().ConfigureAwait(true)).Where(static n => n.Tag == "td" && n.HasClass("person-roles"))];
        DomNode first = cells[0].All().Single(static n => n.HasClass("person-role"));
        DomNode more = cells[0].All().Single(static n => n.HasClass("more-roles"));

        Assert.Equal("Lead", first.Text.Trim());
        Assert.Contains("+2", more.Text, StringComparison.Ordinal);
        string hidden = more.All().Single(static n => n.HasClass("visually-hidden")).Text;
        Assert.Contains("Cashier", hidden, StringComparison.Ordinal);
        Assert.Contains("Member", hidden, StringComparison.OrdinalIgnoreCase);

        // "Member" is named when it is the only one.
        Assert.NotEmpty(cells[1].Text.Trim());
        Assert.DoesNotContain(cells[1].All(), static n => n.HasClass("more-roles"));
    }

    [Fact]
    public async Task TheHeadBox_IsHalfSet_WhileSomeRowsAreChosen()
    {
        DomRenderer page = await this.OpenAsync(s_accounts, static staff =>
        {
            staff.Accounts.Add(Account("Lan", "member"));
            staff.Accounts.Add(Account("Minh", "member"));
        }).ConfigureAwait(true);
        DomNode box = (await page.NodesAsync().ConfigureAwait(true)).First(static n => n.HasClass("act-select"));

        await page.RaiseAsync(box, "onchange", new ChangeEventArgs { Value = true }).ConfigureAwait(true);
        Assert.EndsWith("|True", this.Js.Calls.Last(static c => c.Identifier == "nxMixed").Arguments, StringComparison.Ordinal);

        await page.RaiseAsync(await page.ByIdAsync("members-select-all").ConfigureAwait(true), "onchange", new ChangeEventArgs { Value = true }).ConfigureAwait(true);
        Assert.EndsWith("|False", this.Js.Calls.Last(static c => c.Identifier == "nxMixed").Arguments, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AllWhoMatch_AreChosenAcrossPages_AndLockingThatMany_AsksForTheirNumber()
    {
        DomRenderer page = await this.OpenAsync(s_accounts, static staff =>
        {
            for (int i = 0; i < 60; i++)
            {
                staff.Accounts.Add(Account("Nguoi " + i.ToString("00", CultureInfo.InvariantCulture), "member"));
            }
        }).ConfigureAwait(true);
        _ = this.Session.Members.SetMemberDisabledAsync(default, default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Ok));
        await page.RaiseAsync(await page.ByIdAsync("members-select-all").ConfigureAwait(true), "onchange", new ChangeEventArgs { Value = true }).ConfigureAwait(true);

        await page.ClickAsync(await page.ByIdAsync("members-select-everybody").ConfigureAwait(true)).ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("bulk-lock").ConfigureAwait(true)).ConfigureAwait(true);
        DomNode count = await page.ByIdAsync("bulk-count").ConfigureAwait(true);
        await page.RaiseAsync(count, "oninput", new ChangeEventArgs { Value = "59" }).ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("bulk-confirm").ConfigureAwait(true)).ConfigureAwait(true);

        Assert.DoesNotContain(this.Session.Members.ReceivedCalls(), static c => c.GetMethodInfo().Name == "SetMemberDisabledAsync");
        Assert.Contains("Bulk_Error_Count", (await page.NodesAsync().ConfigureAwait(true))[0].Text, StringComparison.Ordinal);

        // The ids were frozen when they were chosen: they are the sixty, not the fifty of the page.
        await page.RaiseAsync(await page.ByIdAsync("bulk-count").ConfigureAwait(true), "oninput", new ChangeEventArgs { Value = "60" }).ConfigureAwait(true);
        Task run = page.ClickAsync(await page.ByIdAsync("bulk-confirm").ConfigureAwait(true));
        for (int i = 0; i < 200 && !run.IsCompleted; i++)
        {
            this.Time.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(1).ConfigureAwait(true);
        }

        await run.ConfigureAwait(true);
        Assert.Equal(60, this.Session.Members.ReceivedCalls().Count(static c => c.GetMethodInfo().Name == "SetMemberDisabledAsync"));
    }

    [Theory]
    [InlineData("bulk-lock", "Bulk_Confirm_Lock")]
    [InlineData("bulk-unlock", "Bulk_Confirm_Unlock")]
    public async Task TheQuestionBeforeActingOnSeveral_NamesTheAct_OnItsButton(string act, string name)
    {
        DomRenderer page = await this.OpenAsync(s_accounts, static staff => staff.Accounts.Add(Account("Lan", "member"))).ConfigureAwait(true);
        await page.RaiseAsync(await page.ByIdAsync("members-select-all").ConfigureAwait(true), "onchange", new ChangeEventArgs { Value = true }).ConfigureAwait(true);

        await page.ClickAsync(await page.ByIdAsync(act).ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Equal(name, (await page.ByIdAsync("bulk-confirm").ConfigureAwait(true)).Text.Trim());
    }

    [Theory]
    [InlineData("bulk-add-role", "Bulk_AddRole", "Bulk_Confirm_AddRole")]
    [InlineData("bulk-remove-role", "Bulk_RemoveRole", "Bulk_Confirm_RemoveRole")]
    public async Task TheQuestionAboutARole_NamesTheAct_AndTheNumberOnceTheRoleIsChosen(string act, string before, string after)
    {
        DomRenderer page = await this.OpenAsync([.. s_accounts, AdminPermissions.RoleAssign],
            static staff => staff.Accounts.Add(Account("Lan", "member", "cashier"))).ConfigureAwait(true);
        await page.RaiseAsync(await page.ByIdAsync("members-select-all").ConfigureAwait(true), "onchange", new ChangeEventArgs { Value = true }).ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync(act).ConfigureAwait(true)).ConfigureAwait(true);
        Assert.Equal(before, (await page.ByIdAsync("bulk-confirm").ConfigureAwait(true)).Text.Trim());

        await page.RaiseAsync(await page.ByIdAsync("bulk-role").ConfigureAwait(true), "onchange", new ChangeEventArgs { Value = "cashier" }).ConfigureAwait(true);

        Assert.Equal(after, (await page.ByIdAsync("bulk-confirm").ConfigureAwait(true)).Text.Trim());
    }

    [Fact]
    public async Task ADepartmentAndASearch_NarrowTheQuestion_AndStayOutOfTheAddress()
    {
        DomRenderer page = await this.OpenAsync([AdminPermissions.StaffRecordRead], static staff =>
        {
            StaffRecordSnapshot record = staff.Add("Lan Nguyen");
            staff[record.RecordId] = record with { Work = new StaffWork(Department: "Kho") };
        }).ConfigureAwait(true);

        await page.RaiseAsync(await page.ByIdAsync("people-department").ConfigureAwait(true), "onchange", new ChangeEventArgs { Value = "Kho" }).ConfigureAwait(true);
        Task typing = page.RaiseAsync(await page.ByIdAsync("people-search").ConfigureAwait(true), "oninput", new ChangeEventArgs { Value = "Lan" });
        this.Time.Advance(MemberSearch.Debounce);
        await typing.ConfigureAwait(true);

        PeopleQuery last = this.Questions().Last();
        Assert.Equal(("Kho", "Lan"), (last.Department, last.Search));
        Assert.DoesNotContain(this.Navigation.Visited.Append(this.Navigation.Uri), static a => a.Contains("Kho", StringComparison.Ordinal) || a.Contains("Lan", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AReaderOfAccounts_AsksNothingOfTheRecords_AndNothingItMayNot()
    {
        DomRenderer page = await this.OpenAsync([AdminPermissions.MemberRead], static staff => staff.Accounts.Add(Account("Lan", "member")),
            "members?work=left&missing=1&contract=30&sort=start&role=" + Guid.CreateVersion7().ToString("N")).ConfigureAwait(true);

        PeopleQuery asked = this.Questions().Last();

        Assert.Equal(
            (StaffEmploymentFilter.All, false, 0, Guid.Empty, PeopleSort.Name),
            (asked.Employment, asked.MissingOnly, asked.ContractExpiringDays, asked.RoleId, asked.Sort));
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") is "people-work" or "people-department" or "members-sort-start").ConfigureAwait(true));
    }

    [Fact]
    public async Task TheTotal_StandsBesideTheTitle_WhichStaysTheMenuWord()
    {
        DomRenderer page = await this.OpenAsync(s_accounts, static staff => staff.Accounts.Add(Account("Lan", "member"))).ConfigureAwait(true);

        IReadOnlyList<DomNode> nodes = await page.NodesAsync().ConfigureAwait(true);

        Assert.Equal("Nav_Members", nodes.SelectMany(static n => n.All()).First(static n => n.Tag == "h1").Text.Trim());
        _ = await page.ByIdAsync("members-total").ConfigureAwait(true);
    }

    [Fact]
    public async Task SwitchingSignInOff_DropsWhatWasTyped()
    {
        this.SignsInAsAdmin = true;
        DomRenderer page = await this.OpenAsync(
            [AdminPermissions.StaffRecordRead, AdminPermissions.StaffRecordManage, AdminPermissions.MemberCreate], static _ => { }).ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("members-add").ConfigureAwait(true)).ConfigureAwait(true);
        await this.SwitchAsync(page, true).ConfigureAwait(true);
        await page.RaiseAsync(await page.ByIdAsync("pa-email").ConfigureAwait(true), "oninput", new ChangeEventArgs { Value = "lan@acme.test" }).ConfigureAwait(true);

        await this.SwitchAsync(page, false).ConfigureAwait(true);
        await this.SwitchAsync(page, true).ConfigureAwait(true);

        Assert.Equal(string.Empty, (await page.ByIdAsync("pa-email").ConfigureAwait(true)).Attribute("value") ?? string.Empty);
    }

    [Fact]
    public async Task AnErasedAccount_IsNotCalledALockedOne()
    {
        DomRenderer page = await this.OpenAsync(s_accounts, static staff => staff.Accounts.Add(
            new AdminMemberSnapshot(Guid.CreateVersion7(), string.Empty, string.Empty, MemberStatus.Disabled, false, [], 1, 0, 0))).ConfigureAwait(true);

        DomNode cell = (await page.NodesAsync().ConfigureAwait(true)).Single(static n => n.Tag == "td" && n.HasClass("person-sign-in"));

        Assert.Equal("Bulk_Block_Erased", cell.Text.Trim());
    }

    [Fact]
    public async Task ASecondPressOnAllWhoMatch_ReadsOnce()
    {
        DomRenderer page = await this.OpenAsync(s_accounts, static staff =>
        {
            for (int i = 0; i < 60; i++)
            {
                staff.Accounts.Add(Account("Nguoi " + i.ToString("00", CultureInfo.InvariantCulture), "member"));
            }
        }).ConfigureAwait(true);
        await page.RaiseAsync(await page.ByIdAsync("members-select-all").ConfigureAwait(true), "onchange", new ChangeEventArgs { Value = true }).ConfigureAwait(true);
        DomNode everybody = await page.ByIdAsync("members-select-everybody").ConfigureAwait(true);
        TaskCompletionSource<(OpStatus, PeoplePage?)> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = this.Session.StaffRecords.Configure().ListPeopleAsync(default!, default).ReturnsForAnyArgs(answer.Task);
        int before = this.Questions().Count();

        Task first = page.ClickAsync(everybody);
        Task second = page.ClickAsync(everybody);

        Assert.Equal(before + 1, this.Questions().Count());
        answer.SetResult((OpStatus.Ok, new PeoplePage(default, [], null)));
        await Task.WhenAll(first, second).ConfigureAwait(true);
    }

    [Fact]
    public async Task AfterALockFromItsRow_TheActiveOwnersAreCountedAgain()
    {
        DomRenderer page = await this.OpenAsync(s_accounts, static staff => staff.Accounts.Add(Account("Lan", "member"))).ConfigureAwait(true);
        _ = this.Session.Members.SetMemberDisabledAsync(default, default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Ok));
        int before = this.Questions().Count(static q => q.RoleId != Guid.Empty);
        DomNode act = (await page.NodesAsync().ConfigureAwait(true))[0].All().First(static n => n.Tag == "button" && n.HasClass("act-lock") && n.HasClass("menu__item"));
        await page.ClickAsync(act).ConfigureAwait(true);

        await page.ClickAsync(await page.ByIdAsync("lock-confirm").ConfigureAwait(true)).ConfigureAwait(true);

        Assert.True(before > 0);
        Assert.Equal(before + 1, this.Questions().Count(static q => q.RoleId != Guid.Empty));
    }

    private async Task SwitchAsync(DomRenderer page, bool on)
        => await page.RaiseAsync(await page.ByIdAsync("pa-sign-in").ConfigureAwait(true), "onchange", new ChangeEventArgs { Value = on }).ConfigureAwait(true);

    private IEnumerable<PeopleQuery> Questions()
        => this.Session.StaffRecords.ReceivedCalls()
            .Where(static c => c.GetMethodInfo().Name == "ListPeopleAsync")
            .Select(static c => (PeopleQuery)c.GetArguments()[0]!);

    private static AdminMemberSnapshot Account(string name, params string[] roles)
        => new(Guid.CreateVersion7(), name, name.Replace(' ', '.') + "@acme.test", MemberStatus.Active, false, [.. roles.Select(RoleGrantWire.Permanent)], 1, 1, 1);

    private static OrganizationRoleDefinitionWire Role(string slug, short priority)
        => new() { RoleId = Guid.CreateVersion7(), Slug = slug, DisplayName = char.ToUpperInvariant(slug[0]) + slug[1..], Priority = priority, Permissions = [], Inherits = [] };

    private async Task<DomRenderer> OpenAsync(string[] nodes, Action<FakeStaffRecords> arrange, string address = "members")
    {
        await this.SignInAsync(nodes, address).ConfigureAwait(true);
        this._staff = new FakeStaffRecords(this.Session.StaffRecords)
        {
            Administers = nodes.Contains(AdminPermissions.MemberRead) && nodes.Contains(AdminPermissions.MemberUpdate),
        };
        arrange(this._staff);
        this._staff.ServeNumbered();
        OrganizationRoleDefinitionWire[] roles = [Role("member", 100), Role("cashier", 50), Role("lead", 150), Role("owner", 255)];
        _ = this.Session.Roles.ListOrganizationRolesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, roles)));
        return await this.RenderAsync<Members>().ConfigureAwait(true);
    }
}
