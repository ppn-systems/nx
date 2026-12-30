// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Socket.Identity;
using Nx.Web.Components;
using Nx.Web.Layout;
using Nx.Web.Pages;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests;

/// <summary>Who sees what of staff records on the real pages. Without resources a text is its key.</summary>
[SuppressMessage("Usage", "BL0006", Justification = "DomRenderer is a renderer.")]
[SuppressMessage("Reliability", "CA2000", Justification = "The harness disposes every page it rendered.")]
public sealed class StaffPageTests : CrmHarness
{
    private const string Read = AdminPermissions.StaffRecordRead;
    private const string Manage = AdminPermissions.StaffRecordManage;
    private const string Directory = AdminPermissions.MemberRead;
    private const string Administer = AdminPermissions.MemberUpdate;

    private static readonly Guid s_account = Guid.CreateVersion7();

    private StaffFake _staff = default!;

    [Theory]
    [InlineData(new[] { AdminPermissions.AuditRead }, false, false, false)]
    [InlineData(new[] { Read }, true, false, false)]
    [InlineData(new[] { Read, Manage }, true, false, true)]
    [InlineData(new[] { Read, Directory }, true, true, false)]
    [InlineData(new[] { Manage, AdminPermissions.AuditRead }, false, false, false)]
    [InlineData(new[] { Directory, Administer }, true, false, false)]
    public async Task TheMembersPage_ShowsWhatTheCallerMay(string[] nodes, bool entry, bool tabs, bool add)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        DomRenderer page = await this.OpenAsync<Members>(nodes, "members").ConfigureAwait(true);

        Assert.Equal(entry, NavItem.For(this.Admin.Can).Any(static i => i.Href == "members"));
        Assert.Equal(tabs, await page.FindAsync(static n => n.Attribute("id") == "members-views").ConfigureAwait(true) is not null);

        // A reader of records sees the employees at "members"; everybody else sees today's accounts.
        Assert.Equal(!nodes.Contains(Read), await page.FindAsync(static n => n.Attribute("id") == "members-table").ConfigureAwait(true) is not null);
        Assert.Equal(add, await page.FindAsync(static n => n.Attribute("id") == "staff-add").ConfigureAwait(true) is not null);
        if (!nodes.Contains(Read))
        {
            Assert.Empty(this.Session.StaffRecords.ReceivedCalls());
            Assert.DoesNotContain("Staff_", await TextsAsync(page).ConfigureAwait(true), StringComparison.Ordinal);
        }
        else
        {
            Assert.NotEmpty(this.Session.StaffRecords.ReceivedCalls());
        }

        if (!nodes.Contains(Directory))
        {
            Assert.DoesNotContain(this.Session.Members.ReceivedCalls(), static c => c.GetMethodInfo().Name == "ListMembersForAdminAsync");
        }
    }

    [Fact]
    public void ReadingRecordsBesideConversations_OpensNoScreenOfTheInbox()
    {
        NavItem[] items = NavItem.For(static node => node is AdminPermissions.ConversationRead or Read);

        Assert.Contains(items, static i => i.Href == "members");
        Assert.DoesNotContain(items, static i => i.Href is "tags" or "quick-replies" or "availability");
    }

    [Theory]
    [InlineData("members?view=accounts")]
    [InlineData("members?check=not-yet-in")]
    public async Task AnAddressThatMeansAccounts_OpensThemForAReader(string address)
    {
        DomRenderer page = await this.OpenAsync<Members>([Read, Directory, Administer], address).ConfigureAwait(true);

        Assert.NotNull(await page.FindAsync(static n => n.Attribute("id") == "members-table").ConfigureAwait(true));
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "staff-table").ConfigureAwait(true));
    }

    [Fact]
    public async Task TheAccounts_MarkThoseWithAndWithoutARecord_AndAnErasedOneNeither()
    {
        Guid without = Guid.CreateVersion7();
        Guid erased = Guid.CreateVersion7();
        DomRenderer page = await this.OpenAsync<Members>(
            [Read, Manage, Directory, Administer],
            "members?view=accounts",
            accounts: [Account(s_account, "Lan"), Account(without, "Minh"), Account(erased, string.Empty) with { Status = MemberStatus.Disabled, Email = string.Empty }])
            .ConfigureAwait(true);

        List<DomNode> cells = [.. (await page.NodesAsync().ConfigureAwait(true)).Where(static n => n.HasClass("member-record"))];

        Assert.Equal(3, cells.Count);
        Assert.Contains(cells, static c => c.Text.Contains("Staff_OpenRecord", StringComparison.Ordinal));
        Assert.Contains(cells, static c => c.Text.Contains("Staff_NoRecord", StringComparison.Ordinal));
        Assert.Contains(cells, static c => c.Text.Trim().Length == 0);
        _ = Assert.Single(await page.NodesAsync().ConfigureAwait(true), static n => n.HasClass("act-record-create"));
    }

    [Fact]
    public async Task ARecordPageOpenedWithoutTheRight_AsksNothingAndSaysNothing()
    {
        Guid id = Guid.CreateVersion7();
        DomRenderer page = await this.OpenAsync<StaffRecord>(
            [Directory], "members/records/" + id, parameters: new() { [nameof(StaffRecord.RecordIdText)] = id.ToString() }).ConfigureAwait(true);

        Assert.Empty(this.Session.StaffRecords.ReceivedCalls());
        Assert.Equal(string.Empty, (await TextsAsync(page).ConfigureAwait(true)).Trim());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheRecordPage_WithAFormOpen_DropsEverything_WhenTheRightOrTheSessionGoes(bool signOut)
    {
        DomRenderer page = await this.OpenRecordAsync([Read, Manage]).ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("staff-edit").ConfigureAwait(true)).ConfigureAwait(true);
        this.Session.StaffRecords.ClearReceivedCalls();
        int questions = this.Js.Calls.Count(static c => c.Identifier == "confirm");

        if (signOut)
        {
            await page.Dispatcher.InvokeAsync(() => this.Admin.SignOutAsync()).ConfigureAwait(true);
        }
        else
        {
            await page.Dispatcher.InvokeAsync(() => this.Data.PushPermissions!([Directory])).ConfigureAwait(true);
        }

        await page.Dispatcher.InvokeAsync(static () => Task.Delay(1)).ConfigureAwait(true);

        Assert.Empty(this.Session.StaffRecords.ReceivedCalls());
        Assert.DoesNotContain("Lan Nguyen", await TextsAsync(page).ConfigureAwait(true), StringComparison.Ordinal);
        Assert.Equal(questions, this.Js.Calls.Count(static c => c.Identifier == "confirm"));
    }

    [Fact]
    public async Task TheRecordPage_PutsNoNameInTheAddressOrTheBrowser()
    {
        DomRenderer page = await this.OpenRecordAsync([Read, Manage]).ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("staff-tab-work").ConfigureAwait(true)).ConfigureAwait(true);

        Assert.DoesNotContain(this.Navigation.Visited, static u => u.Contains("Lan", StringComparison.Ordinal));
        Assert.DoesNotContain(this.Js.Calls, static c => c.Arguments.Contains("Lan", StringComparison.Ordinal));
        Assert.DoesNotContain("PageTitle", await TextsAsync(page).ConfigureAwait(true), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("members/{0}", "")]
    [InlineData("members/{0}/sessions", "?at=devices")]
    public async Task AnOldLinkToAnAccount_LeadsAReaderToTheSignInTabOfItsRecord(string address, string query)
    {
        string at = string.Format(System.Globalization.CultureInfo.InvariantCulture, address, s_account);
        _ = await this.OpenAsync<Member>(
            [Read, Directory], at, parameters: new() { [nameof(Member.MemberIdText)] = s_account.ToString() }).ConfigureAwait(true);

        Guid record = this._staff.Records.Single().RecordId;
        Assert.Contains("members/records/" + record + "/sign-in" + query, this.Navigation.Visited);
    }

    [Theory]
    [InlineData(new[] { Read, Manage, Directory }, true)]
    [InlineData(new[] { Read, Directory }, false)]
    [InlineData(new[] { Directory }, false)]
    public async Task AnAccountWithoutARecord_StaysWhereItWas_AndOffersARecordToAManagerAlone(string[] nodes, bool offers)
    {
        Guid without = Guid.CreateVersion7();
        DomRenderer page = await this.OpenAsync<Member>(
            nodes, "members/" + without, accounts: [Account(without, "Minh")],
            parameters: new() { [nameof(Member.MemberIdText)] = without.ToString() }).ConfigureAwait(true);

        Assert.Equal(offers, await page.FindAsync(static n => n.Attribute("id") == "member-record-actions").ConfigureAwait(true) is not null);
        Assert.DoesNotContain(this.Navigation.Visited, static u => u.Contains("records", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnAccountWhoseRecordCouldNotBeLookedUp_IsOfferedNone()
    {
        Guid without = Guid.CreateVersion7();
        DomRenderer page = await this.OpenAsync<Member>(
            [Read, Manage, Directory], "members/" + without, accounts: [Account(without, "Minh")],
            parameters: new() { [nameof(Member.MemberIdText)] = without.ToString() },
            arrange: () => _ = this.Session.StaffRecords.FindByAccountsAsync(default!, default)
                .ReturnsForAnyArgs(Task.FromResult<(OpStatus, IReadOnlyList<StaffAccountRecord>)>((OpStatus.Fault, []))))
            .ConfigureAwait(true);

        Assert.NotNull(await page.FindAsync(static n => n.Attribute("id") == "member-facts").ConfigureAwait(true));
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "member-record-actions").ConfigureAwait(true));
    }

    [Fact]
    public async Task TheAccountPage_DropsThePickerWithItsRows_WhenTheRightGoes()
    {
        Guid without = Guid.CreateVersion7();
        DomRenderer page = await this.OpenAsync<Member>(
            [Read, Manage, Directory], "members/" + without, accounts: [Account(without, "Lan")],
            parameters: new() { [nameof(Member.MemberIdText)] = without.ToString() }).ConfigureAwait(true);
        await page.ClickAsync(await ByClassAsync(page, "act-record-link").ConfigureAwait(true)).ConfigureAwait(true);
        Assert.NotNull(await page.FindAsync(static n => n.Attribute("id") == "rp-results").ConfigureAwait(true));
        this.Session.StaffRecords.ClearReceivedCalls();

        await this.PushAsync(page, [Directory]).ConfigureAwait(true);
        await this.PushAsync(page, [Read, Manage, Directory]).ConfigureAwait(true);

        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "rp-results").ConfigureAwait(true));
        Assert.DoesNotContain(this.Session.StaffRecords.ReceivedCalls(), static c => c.GetMethodInfo().Name == "ListAsync");
    }

    [Fact]
    public async Task TheAccountPage_DropsTheCreateForm_WhenTheRightGoes()
    {
        Guid without = Guid.CreateVersion7();
        DomRenderer page = await this.OpenAsync<Member>(
            [Read, Manage, Directory], "members/" + without, accounts: [Account(without, "Minh")],
            parameters: new() { [nameof(Member.MemberIdText)] = without.ToString() }).ConfigureAwait(true);
        await page.ClickAsync(await ByClassAsync(page, "act-record-create").ConfigureAwait(true)).ConfigureAwait(true);
        Assert.NotNull(await page.FindAsync(static n => n.Attribute("id") == "sc-name").ConfigureAwait(true));

        await this.PushAsync(page, [Directory]).ConfigureAwait(true);
        await this.PushAsync(page, [Read, Manage, Directory]).ConfigureAwait(true);

        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "sc-name").ConfigureAwait(true));
    }

    [Fact]
    public async Task TheAccountPage_OffersARetryForAFailedLookup_AndThenLeadsToTheRecord()
    {
        int asked = 0;
        DomRenderer page = await this.OpenAsync<Member>(
            [Read, Directory], "members/" + s_account, parameters: new() { [nameof(Member.MemberIdText)] = s_account.ToString() },
            arrange: () => _ = this.Session.StaffRecords.FindByAccountsAsync(default!, default).ReturnsForAnyArgs(_ => Task.FromResult<(OpStatus, IReadOnlyList<StaffAccountRecord>)>(
                ++asked == 1 ? (OpStatus.Fault, []) : (OpStatus.Ok, [new StaffAccountRecord(s_account, this._staff.Records.Single().RecordId)]))))
            .ConfigureAwait(true);
        DomNode notice = await page.ByIdAsync("staff-lookup-failed").ConfigureAwait(true);

        await page.ClickAsync(notice.All().Single(static n => n.Handlers.ContainsKey("onclick"))).ConfigureAwait(true);

        Assert.Contains("members/records/" + this._staff.Records.Single().RecordId + "/sign-in", this.Navigation.Visited);
    }

    [Fact]
    public async Task TheAccounts_ForgetTheirRecords_WhenTheRightGoes()
    {
        DomRenderer page = await this.OpenAsync<Members>([Read, Directory], "members?view=accounts").ConfigureAwait(true);
        this.Session.StaffRecords.ClearReceivedCalls();

        await this.PushAsync(page, [Directory]).ConfigureAwait(true);
        await this.PushAsync(page, [Read, Directory]).ConfigureAwait(true);

        _ = Assert.Single(this.Session.StaffRecords.ReceivedCalls(), static c => c.GetMethodInfo().Name == "FindByAccountsAsync");
    }

    [Fact]
    public async Task TheEmployees_GiveWayToTheLoadedAccounts_WhenTheRightGoes()
    {
        DomRenderer page = await this.OpenAsync<Members>([Read, Directory, Administer], "members").ConfigureAwait(true);

        await this.PushAsync(page, [Directory, Administer]).ConfigureAwait(true);

        Assert.Contains("Lan", (await page.ByIdAsync("members-table").ConfigureAwait(true)).Text, StringComparison.Ordinal);
        await this.PushAsync(page, [Read, Directory, Administer]).ConfigureAwait(true);
        Assert.NotNull(await page.FindAsync(static n => n.Attribute("id") == "members-table").ConfigureAwait(true));
    }

    [Fact]
    public async Task ARecordAddressWithoutTheRight_IsLeftForAPageThePersonMayOpen()
    {
        string address = "members/records/" + Guid.CreateVersion7();
        await this.SignInAsync([Directory], address).ConfigureAwait(true);

        _ = await this.RenderAsync<MainLayout>().ConfigureAwait(true);

        Assert.Contains("members", this.Navigation.Visited);
    }

    [Theory]
    [InlineData("act-export", "Dsr_Export_Staff")]
    [InlineData("act-erase", "Dsr_Erase_Effect_Staff")]
    public async Task TheDataDialogs_SayWhatBecomesOfAnEmploymentRecord(string action, string sentence)
    {
        DomRenderer page = await this.OpenAsync<Members>(EveryNode.ButStaffRecords, "members").ConfigureAwait(true);

        await page.ClickAsync(await ByClassAsync(page, action).ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Contains(sentence, await TextsAsync(page).ConfigureAwait(true), StringComparison.Ordinal);
    }

    private static async Task<DomNode> ByClassAsync(DomRenderer page, string name)
        => (await page.NodesAsync().ConfigureAwait(true)).First(n => n.HasClass(name));

    private async Task PushAsync(DomRenderer page, string[] nodes)
    {
        await page.Dispatcher.InvokeAsync(() => this.Data.PushPermissions!(nodes)).ConfigureAwait(true);
        await page.Dispatcher.InvokeAsync(static () => Task.Delay(1)).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LinkingFromARecord_SaysWhomTheSearchCannotFind_WithoutTheAdministrativeList(bool administers)
    {
        DomRenderer page = await this.OpenRecordAsync(
            administers ? [Read, Manage, Directory, Administer] : [Read, Manage, Directory], tab: StaffAddresses.SignInTab, linked: false)
            .ConfigureAwait(true);

        await page.ClickAsync(await page.ByIdAsync("staff-link-account").ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Equal(!administers, await page.FindAsync(static n => n.Attribute("id") == "ap-limit").ConfigureAwait(true) is not null);
        Assert.Equal(administers, await page.FindAsync(static n => n.Attribute("id") == "ap-results").ConfigureAwait(true) is not null);
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    public async Task AnOwnerWithAnOlderRole_IsToldThatRecordsAreAvailable(bool roleHasTheNode, bool sessionHasIt, bool shown)
    {
        string[] nodes = sessionHasIt ? [Read, Directory, Administer, AdminPermissions.RoleRead] : [Directory, Administer, AdminPermissions.RoleRead];
        DomRenderer page = await this.OpenAsync<Members>(
            nodes, sessionHasIt ? "members?view=accounts" : "members",
            accounts: [Account(Me, "Owner") with { RoleGrants = [RoleGrantWire.Permanent("owner")] }],
            roles: [new OrganizationRoleDefinitionWire { Slug = "owner", Priority = 255, Permissions = roleHasTheNode ? [Read] : [Directory] }])
            .ConfigureAwait(true);

        Assert.Equal(shown, await page.FindAsync(static n => n.Attribute("id") == "staff-available").ConfigureAwait(true) is not null);
    }

    [Theory]
    [InlineData(new[] { "admin", "hr" }, new[] { "admin" }, false, false)]
    [InlineData(new[] { "owner" }, new[] { "admin" }, true, false)]
    [InlineData(new[] { "admin", "hr" }, new[] { "hr", "teacher" }, true, true)]
    [InlineData(new[] { "teacher" }, new[] { "hr" }, true, true)]
    public async Task TheRoleDialog_OffersStaffRolesToAnOwner_AndKeepsOneAlreadyHeld(string[] mine, string[] held, bool offered, bool needsOwner)
    {
        ArgumentNullException.ThrowIfNull(mine);
        Guid other = Guid.CreateVersion7();
        DomRenderer page = await this.OpenAsync<Members>(
            [Directory, Administer, AdminPermissions.RoleRead, AdminPermissions.RoleAssign],
            "members",
            accounts:
            [
                Account(Me, "Me") with { RoleGrants = [.. mine.Select(RoleGrantWire.Permanent)] },
                Account(other, "Other") with { RoleGrants = [.. held.Select(RoleGrantWire.Permanent)] },
            ],
            roles: s_roles).ConfigureAwait(true);
        MemberDialogs shown = (await page.ComponentAsync<MemberDialogs>().ConfigureAwait(true))!;
        await page.Dispatcher.InvokeAsync(() =>
        {
            shown.Screen.RoleAssignment.Open(shown.Screen.Visible.Single(r => r.MemberId == other));
        }).ConfigureAwait(true);
        await page.Dispatcher.InvokeAsync(shown.OnStateChanged.InvokeAsync).ConfigureAwait(true);

        string text = (await page.FindAsync(static n => n.Attribute("aria-labelledby") == "mr-title").ConfigureAwait(true))!.Text;

        Assert.Equal(offered, text.Contains("role-hr", StringComparison.Ordinal));
        Assert.Equal(needsOwner, text.Contains("Staff_RoleNeedsOwner", StringComparison.Ordinal));
    }

    private static readonly OrganizationRoleDefinitionWire[] s_roles =
    [
        new() { Slug = "owner", DisplayName = "role-owner", Priority = 255, Permissions = ["*", Read, Manage] },
        new() { Slug = "admin", DisplayName = "role-admin", Priority = 200, Permissions = ["organization.*"] },
        new() { Slug = "hr", DisplayName = "role-hr", Priority = 50, Permissions = [Read, Manage] },
        new() { Slug = "teacher", DisplayName = "role-teacher", Priority = 10, Permissions = ["chat.message.post"] },
    ];

    private static AdminMemberSnapshot Account(Guid id, string name)
        => new(id, name, name.Length == 0 ? string.Empty : "account@acme.test", MemberStatus.Active, false, [], 0, 1, 0);

    private static async Task<string> TextsAsync(DomRenderer page)
    {
        IReadOnlyList<DomNode> nodes = await page.NodesAsync().ConfigureAwait(true);
        return nodes[0].Text;
    }

    private async Task<DomRenderer> OpenAsync<TPage>(
        string[] nodes,
        string address,
        IReadOnlyList<AdminMemberSnapshot>? accounts = null,
        OrganizationRoleDefinitionWire[]? roles = null,
        Dictionary<string, object?>? parameters = null,
        Action? arrange = null)
        where TPage : IComponent
    {
        await this.SignInAsync(nodes, address).ConfigureAwait(true);
        this._staff = new StaffFake(this.Session.StaffRecords);
        _ = this._staff.Add("Lan Nguyen", s_account, "Lan");
        IReadOnlyList<AdminMemberSnapshot> members = accounts ?? [Account(s_account, "Lan")];
        _ = this.Session.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, members)));
        _ = this.Session.Roles.ListOrganizationRolesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, roles ?? [])));
        IReadOnlyList<DeviceSessionSnapshot> devices = [];
        _ = this.Session.DeviceSessions.ListMemberDeviceSessionsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, devices)));
        arrange?.Invoke();
        return await this.RenderAsync<TPage>(parameters).ConfigureAwait(true);
    }

    private async Task<DomRenderer> OpenRecordAsync(string[] nodes, string tab = StaffAddresses.PersonalTab, bool linked = true)
    {
        Guid id = Guid.CreateVersion7();
        Dictionary<string, object?> parameters = new()
        {
            [nameof(StaffRecord.RecordIdText)] = id.ToString(),
            [nameof(StaffRecord.TabKey)] = tab,
        };
        return await this.OpenAsync<StaffRecord>(
            nodes,
            StaffAddresses.Record(id, tab),
            parameters: parameters,
            arrange: () => this._staff[id] = StaffFake.Snapshot(id, "Lan Nguyen", linked ? s_account : default, linked ? "Lan" : string.Empty))
            .ConfigureAwait(true);
    }
}
