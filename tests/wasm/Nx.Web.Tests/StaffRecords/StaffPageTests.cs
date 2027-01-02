// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using NSubstitute;
using NSubstitute.Extensions;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.People;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Socket.Identity.Members;
using Nx.Socket.Identity.Sessions;
using Nx.Socket.Identity.StaffRecords;
using Nx.Web.Components.People.Dialogs;
using Nx.Web.Layout;
using Nx.Web.Pages.People;
using Nx.Web.Tests.Crm;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Screens.StaffRecords;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.StaffRecords;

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

    private FakeStaffRecords _staff = default!;

    [Theory]
    [InlineData(new[] { AdminPermissions.AuditRead }, false, false, false)]
    [InlineData(new[] { Read }, true, true, false)]
    [InlineData(new[] { Read, Manage }, true, true, true)]
    [InlineData(new[] { Read, Directory }, true, true, false)]
    [InlineData(new[] { Manage, AdminPermissions.AuditRead }, false, false, false)]
    [InlineData(new[] { Directory, Administer }, true, false, false)]
    public async Task TheMembersPage_ShowsWhatTheCallerMay(string[] nodes, bool entry, bool people, bool add)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        DomRenderer page = await this.OpenAsync<Members>(nodes, "members").ConfigureAwait(true);

        Assert.Equal(entry, NavItem.For(this.Admin.Can).Any(static i => i.Href == "members"));

        // One list for both readers; its ids say which of the two is reading.
        Assert.Equal(people, await page.FindAsync(static n => n.Attribute("id") == "people-table").ConfigureAwait(true) is not null);
        Assert.Equal(!people, await page.FindAsync(static n => n.Attribute("id") == "members-table").ConfigureAwait(true) is not null);
        Assert.Equal(add, await page.FindAsync(static n => n.Attribute("id") == "members-add").ConfigureAwait(true) is not null);
        if (!nodes.Contains(Read))
        {
            // The list of people is the only thing asked, and nothing of the records is asked of it or drawn.
            Assert.All(this.Session.StaffRecords.ReceivedCalls(), static c =>
            {
                Assert.Equal("ListPeopleAsync", c.GetMethodInfo().Name);
                PeopleQuery query = (PeopleQuery)c.GetArguments()[0]!;
                Assert.Equal((StaffEmploymentFilter.All, false, 0, false), (query.Employment, query.MissingOnly, query.ContractExpiringDays, query.RetentionOverOnly));
            });
            string text = await TextsAsync(page).ConfigureAwait(true);
            Assert.DoesNotContain("Staff_", text, StringComparison.Ordinal);
            Assert.DoesNotContain("People_NoSignIn", text, StringComparison.Ordinal);
            Assert.DoesNotContain("People_Limited", text, StringComparison.Ordinal);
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

    [Theory]
    [InlineData(new[] { Read }, "People_LimitedEmail", false)]
    [InlineData(new[] { Read, Directory }, "People_LimitedLocked", false)]
    [InlineData(new[] { Read, Directory, Administer }, null, true)]
    public async Task TheColumnsOfTheList_FollowTheAdministrativeRight(string[] nodes, string? line, bool administers)
    {
        DomRenderer page = await this.OpenAsync<Members>(nodes, "members").ConfigureAwait(true);

        DomNode? limited = await page.FindAsync(static n => n.Attribute("id") == "people-limited").ConfigureAwait(true);
        Assert.Equal(line, limited?.Text.Trim());
        Assert.Equal(administers, (await page.ByIdAsync("people-table").ConfigureAwait(true)).Text.Contains("Members_RolesColumn", StringComparison.Ordinal));
        Assert.Equal(administers, await page.FindAsync(static n => n.HasClass("act-edit")).ConfigureAwait(true) is not null);
    }

    [Theory]
    [InlineData("members-select-all")]
    [InlineData("act-select")]
    public async Task SelectingOnTheList_ShowsTheBarOfTheBulkActions(string control)
    {
        DomRenderer page = await this.OpenAsync<Members>(
            [Read, Directory, Administer, AdminPermissions.MemberDisable], "members").ConfigureAwait(true);
        DomNode box = (await page.NodesAsync().ConfigureAwait(true)).Single(n => n.Attribute("id") == control || n.HasClass(control));

        await page.RaiseAsync(box, "onchange", new ChangeEventArgs { Value = true }).ConfigureAwait(true);

        Assert.NotNull(await page.FindAsync(static n => n.Attribute("id") == "bulk-bar").ConfigureAwait(true));
    }

    [Fact]
    public async Task AnAccountAndAPersonWithoutOne_AreRowsOfOneList()
    {
        DomRenderer page = await this.OpenAsync<Members>(
            [Read, Directory, Administer, AdminPermissions.MemberDisable], "members", arrange: () => _ = this._staff.Add("Minh")).ConfigureAwait(true);

        List<DomNode> cells = [.. (await page.NodesAsync().ConfigureAwait(true)).Where(static n => n.Tag == "td" && n.HasClass("person-sign-in"))];

        Assert.Equal(2, cells.Count);
        _ = Assert.Single(cells, static c => c.Text.Contains("People_NoSignIn", StringComparison.Ordinal));
        _ = Assert.Single(await page.NodesAsync().ConfigureAwait(true), static n => n.HasClass("act-select"));
    }

    [Fact]
    public async Task TheNameCell_HoldsTheNameAlone_WithPositionDepartmentAndAvatarBesideIt()
    {
        DomRenderer page = await this.OpenAsync<Members>(
            [Read], "members", arrange: () =>
            {
                StaffRecordSnapshot record = this._staff.Records.Single();
                this._staff[record.RecordId] = record with { Work = new StaffWork(Position: "Cashier") };
            }).ConfigureAwait(true);

        List<DomNode> cells = [.. (await page.NodesAsync().ConfigureAwait(true)).Where(static n => n.Tag == "td")];

        Assert.Equal("Lan Nguyen", cells.Single(static c => c.HasClass("person-name")).Text.Trim());
        Assert.Contains("Cashier", cells.Single(static c => c.HasClass("person-work")).Text, StringComparison.Ordinal);
        Assert.NotEmpty(cells.Single(static c => c.HasClass("cell-portrait")).Text.Trim());
    }

    [Theory]
    [InlineData(new[] { Read, Directory, Administer }, "person-sign-in")]
    [InlineData(new[] { Directory, Administer }, "person-sign-in")]
    public async Task AnAccountInOrder_HasNoBadge(string[] nodes, string cell)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        long seen = this.Time.GetUtcNow().ToUnixTimeMilliseconds();
        DomRenderer page = await this.OpenAsync<Members>(
            nodes, "members", accounts: [Account(s_account, "Lan") with { LastSeenAtUnixMs = seen }]).ConfigureAwait(true);

        DomNode sign = (await page.NodesAsync().ConfigureAwait(true)).Single(n => n.Tag == "td" && n.HasClass(cell));

        Assert.Contains(sign.All(), static n => n.HasClass("last-seen"));
        Assert.DoesNotContain(sign.All(), static n => n.HasClass("badge"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhoCannotBeChosen_HasADisabledBox_WhoseLabelIsTheReason(bool reader)
    {
        string[] nodes = reader ? [Read, Directory, Administer] : [Directory, Administer];
        DomRenderer page = await this.OpenAsync<Members>(
            [.. nodes, AdminPermissions.MemberDisable], "members", accounts: [Account(Me, "Owner")]).ConfigureAwait(true);

        DomNode label = (await page.NodesAsync().ConfigureAwait(true)).Single(
            static n => n.Tag == "label" && n.All().Any(static c => c.Tag == "input" && c.Has("disabled") && c.HasClass("act-select")));

        Assert.Equal("Bulk_Block_Self", label.Attribute("title"));
        Assert.Equal("Bulk_Block_Self", label.Text.Trim());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheAccountList_HasAFilterButton_OnlyWithThePanelItOpens(bool administers)
    {
        string[] nodes = administers ? [Directory, Administer] : [Directory];
        DomRenderer page = await this.OpenAsync<Members>(nodes, "members", arrange: () =>
        {
            if (!administers)
            {
                _ = this.Session.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>())
                    .Returns(Task.FromResult((OpStatus.Forbidden, (IReadOnlyList<AdminMemberSnapshot>)[])));
            }
        }).ConfigureAwait(true);

        // The panel holds the order of the list for a phone, so both callers have it; the choice by sign-in needs the right.
        Assert.NotNull(await page.FindAsync(static n => n.Attribute("id") == "members-filter").ConfigureAwait(true));
        Assert.NotNull(await page.FindAsync(static n => n.Attribute("id") == "members-filter-toggle").ConfigureAwait(true));
        Assert.NotNull(await page.FindAsync(static n => n.Attribute("id") == "members-filter-panel").ConfigureAwait(true));
        Assert.Equal(administers, await page.FindAsync(static n => n.Attribute("id") == "members-check").ConfigureAwait(true) is not null);
    }

    [Fact]
    public void ReadingRecordsBesideConversations_OpensNoScreenOfTheInbox()
    {
        NavItem[] items = NavItem.For(static node => node is AdminPermissions.ConversationRead or Read);

        Assert.Contains(items, static i => i.Href == "members");
        Assert.DoesNotContain(items, static i => i.Href is "tags" or "quick-replies" or "availability");
    }

    [Fact]
    public async Task AnAddressWithACheck_AsksTheListThatQuestion()
    {
        _ = await this.OpenAsync<Members>([Read, Directory, Administer], "members?check=not-yet-in").ConfigureAwait(true);

        _ = this.Session.StaffRecords.Received(1).ListPeopleAsync(
            Arg.Is<PeopleQuery>(static q => q.SignIn == PeopleSignInFilter.NotYetIn && q.Employment == StaffEmploymentFilter.All),
            Arg.Any<CancellationToken>());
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
        ArgumentNullException.ThrowIfNull(query);
        string at = string.Format(System.Globalization.CultureInfo.InvariantCulture, address, s_account);
        _ = await this.OpenAsync<Member>(
            [Read, Directory], at, parameters: new()
            {
                [nameof(Member.MemberIdText)] = s_account.ToString(),
                [nameof(Member.TabKey)] = query.Length == 0 ? null : "sessions",
            }).ConfigureAwait(true);

        Guid record = this._staff.Records.Single().RecordId;
        Assert.Contains("members/records/" + record + "/sign-in" + query, this.Navigation.Visited);
    }

    [Fact]
    public async Task AnAccountWithoutARecord_ShowsTheSamePage_AndOnlyTheFirstSaveMakesOne()
    {
        Guid without = Guid.CreateVersion7();
        DomRenderer page = await this.OpenAccountAsync([Read, Manage, Directory], without).ConfigureAwait(true);

        Assert.NotNull(await page.FindAsync(static n => n.Attribute("id") == "staff-tabs").ConfigureAwait(true));
        Assert.NotNull(await page.FindAsync(static n => n.Attribute("id") == "staff-missing-data").ConfigureAwait(true));
        await page.ClickAsync(await page.ByIdAsync("staff-edit").ConfigureAwait(true)).ConfigureAwait(true);
        _ = this.Session.StaffRecords.DidNotReceiveWithAnyArgs().EnsureRecordAsync(default, default, default);
        _ = Assert.Single(this._staff.Records);
        Assert.DoesNotContain(this.Navigation.Visited, static u => u.Contains("records", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheOldDevicesAddressOfAnAccountWithoutARecord_LeadsToTheDevices()
    {
        Guid without = Guid.CreateVersion7();
        _ = await this.OpenAsync<Member>(
            [.. EveryPermission.ButStaffRecords, Read], "members/" + without + "/sessions", accounts: [Account(without, "Minh")],
            parameters: new() { [nameof(Member.MemberIdText)] = without.ToString(), [nameof(Member.TabKey)] = "sessions" }).ConfigureAwait(true);

        Assert.NotEmpty(this.Js.Focused);
    }

    [Fact]
    public async Task AnAccountNobodyAnswersFor_IsShownAsAnAccount()
    {
        Guid unseen = Guid.CreateVersion7();
        DomRenderer page = await this.OpenAsync<Member>(
            [Read, Manage, Directory], "members/" + unseen, parameters: new() { [nameof(Member.MemberIdText)] = unseen.ToString() })
            .ConfigureAwait(true);

        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "staff-tabs").ConfigureAwait(true));
        Assert.Contains("Member_NotFound", await TextsAsync(page).ConfigureAwait(true), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(new[] { Read, Manage, Directory }, true)]
    [InlineData(new[] { Read, Directory }, false)]
    public async Task APersonWhoDoesNotSignIn_IsOfferedASignInByThoseWhoMayGiveOne(string[] nodes, bool manages)
    {
        this.SignsInAsAdmin = true;
        DomRenderer page = await this.OpenRecordAsync(
            manages ? [.. nodes, AdminPermissions.MemberCreate] : nodes, StaffRoutes.SignInTab, linked: false).ConfigureAwait(true);

        Assert.NotNull(await page.FindAsync(static n => n.Attribute("id") == "staff-no-account").ConfigureAwait(true));
        Assert.Equal(manages, await page.FindAsync(static n => n.Attribute("id") == "staff-give-sign-in").ConfigureAwait(true) is not null);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheAddDialog_AsksForAnEmailAndAPassword_OnlyOnceSignInIsAllowed(bool creates)
    {
        this.SignsInAsAdmin = true;
        DomRenderer page = await this.OpenAsync<Members>(
            creates ? [Read, Manage, Directory, AdminPermissions.MemberCreate] : [Read, Manage, Directory], "members").ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("members-add").ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Equal(creates, await page.FindAsync(static n => n.Attribute("id") == "pa-sign-in").ConfigureAwait(true) is not null);
        Assert.Equal(!creates, await page.FindAsync(static n => n.Attribute("id") == "pa-admin-only").ConfigureAwait(true) is not null);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") is "pa-email" or "pa-password").ConfigureAwait(true));
        Assert.Equal("Members_Add", (await page.ByIdAsync("pa-submit").ConfigureAwait(true)).Text.Trim());
        if (!creates)
        {
            return;
        }

        await page.RaiseAsync(await page.ByIdAsync("pa-sign-in").ConfigureAwait(true), "onchange", new ChangeEventArgs { Value = true }).ConfigureAwait(true);

        _ = await page.ByIdAsync("pa-email").ConfigureAwait(true);
        _ = await page.ByIdAsync("pa-password").ConfigureAwait(true);
        Assert.Equal("Members_Add", (await page.ByIdAsync("pa-submit").ConfigureAwait(true)).Text.Trim());
    }

    [Fact]
    public async Task TheList_DropsEveryTraceOfPeopleWithoutAccounts_WhenTheRightGoes()
    {
        DomRenderer page = await this.OpenAsync<Members>(
            [Read, Directory, Administer], "members", arrange: () => _ = this._staff.Add("Minh")).ConfigureAwait(true);

        // What the server gives a caller without records: the accounts alone.
        _ = this.Session.StaffRecords.Configure().ListPeopleAsync(default!, default).ReturnsForAnyArgs(Task.FromResult((OpStatus.Ok, (PeoplePage?)new PeoplePage(
            default, [new PersonRow(Guid.Empty, s_account, "Lan", "Lan", "account@acme.test", "", "", "", "", 0, 0, default, Account(s_account, "Lan"))], null))));

        await this.PushAsync(page, [Directory, Administer]).ConfigureAwait(true);

        Assert.DoesNotContain("Minh", await TextsAsync(page).ConfigureAwait(true), StringComparison.Ordinal);
        Assert.Contains("Lan", (await page.ByIdAsync("members-table").ConfigureAwait(true)).Text, StringComparison.Ordinal);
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
    [InlineData(false, "act-export", "Dsr_Export_Staff", false)]
    [InlineData(false, "act-erase", "Dsr_Erase_Effect_Staff", false)]
    [InlineData(true, "act-erase", "Dsr_Erase_Effect_Staff", true)]
    public async Task TheDataDialogs_SayWhatBecomesOfAnEmploymentRecord(bool reads, string action, string sentence, bool stays)
    {
        DomRenderer page = await this.OpenAsync<Members>(
            reads ? [.. EveryPermission.ButStaffRecords, Read] : EveryPermission.ButStaffRecords, "members").ConfigureAwait(true);

        await page.ClickAsync(await ByClassAsync(page, action).ConfigureAwait(true)).ConfigureAwait(true);

        string text = await TextsAsync(page).ConfigureAwait(true);
        Assert.Contains(sentence, text, StringComparison.Ordinal);
        Assert.Equal(stays, text.Contains("Dsr_Erase_Effect_Stays", StringComparison.Ordinal));
    }

    private static async Task<DomNode> ByClassAsync(DomRenderer page, string name)
        => (await page.NodesAsync().ConfigureAwait(true)).First(n => n.HasClass(name));

    private async Task PushAsync(DomRenderer page, string[] nodes)
    {
        await page.Dispatcher.InvokeAsync(() => this.Data.PushPermissions!(nodes)).ConfigureAwait(true);
        await page.Dispatcher.InvokeAsync(static () => Task.Delay(1)).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    public async Task AnOwnerWithAnOlderRole_IsToldThatRecordsAreAvailable(bool roleHasTheNode, bool sessionHasIt, bool shown)
    {
        string[] nodes = sessionHasIt ? [Read, Directory, Administer, AdminPermissions.RoleRead] : [Directory, Administer, AdminPermissions.RoleRead];
        DomRenderer page = await this.OpenAsync<Members>(
            nodes, "members",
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
        this._staff = new FakeStaffRecords(this.Session.StaffRecords) { Administers = nodes.Contains(Directory) && nodes.Contains(Administer) };
        _ = this._staff.Add("Lan Nguyen", s_account, "Lan");
        IReadOnlyList<AdminMemberSnapshot> members = accounts ?? [Account(s_account, "Lan")];
        _ = this.Session.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, members)));
        _ = this.Session.Roles.ListOrganizationRolesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, roles ?? [])));
        IReadOnlyList<DeviceSessionSnapshot> devices = [];
        _ = this.Session.DeviceSessions.ListMemberDeviceSessionsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, devices)));
        if (nodes.Contains(Directory))
        {
            this._staff.Accounts.AddRange(members);
        }

        arrange?.Invoke();
        return await this.RenderAsync<TPage>(parameters).ConfigureAwait(true);
    }

    [Fact]
    public async Task AfterAMerge_TheWayBackKeepsTheFilters()
    {
        this.SignsInAsAdmin = true;
        Guid id = Guid.CreateVersion7();
        DomRenderer page = await this.OpenAsync<StaffRecord>(
            [Read, Manage, Directory, Administer], StaffRoutes.Record(id, query: "?work=left"),
            parameters: new() { [nameof(StaffRecord.RecordIdText)] = id.ToString(), [nameof(StaffRecord.TabKey)] = StaffRoutes.PersonalTab },
            arrange: () =>
            {
                this._staff[id] = FakeStaffRecords.Snapshot(id, "Lan Nguyen", default, string.Empty);
                _ = this._staff.Add("Minh");
            }).ConfigureAwait(true);

        foreach (string control in new[] { "act-merge", "act-pick-person", "pm-confirm" })
        {
            DomNode button = (await page.NodesAsync().ConfigureAwait(true)).First(n => n.Attribute("id") == control || n.HasClass(control));
            await page.RaiseAsync(button, "onclick", new MouseEventArgs()).ConfigureAwait(true);
        }

        Assert.EndsWith("?work=left", this.Navigation.Visited[^1], StringComparison.Ordinal);
        Assert.Contains("members/records/", this.Navigation.Visited[^1], StringComparison.Ordinal);
    }

    private async Task<DomRenderer> OpenAccountAsync(string[] nodes, Guid account)
        => await this.OpenAsync<Member>(
            nodes, "members/" + account, accounts: [Account(account, "Minh")],
            parameters: new() { [nameof(Member.MemberIdText)] = account.ToString() }).ConfigureAwait(true);

    private async Task<DomRenderer> OpenRecordAsync(string[] nodes, string tab = StaffRoutes.PersonalTab, bool linked = true)
    {
        Guid id = Guid.CreateVersion7();
        Dictionary<string, object?> parameters = new()
        {
            [nameof(StaffRecord.RecordIdText)] = id.ToString(),
            [nameof(StaffRecord.TabKey)] = tab,
        };
        return await this.OpenAsync<StaffRecord>(
            nodes,
            StaffRoutes.Record(id, tab),
            parameters: parameters,
            arrange: () => this._staff[id] = FakeStaffRecords.Snapshot(id, "Lan Nguyen", linked ? s_account : default, linked ? "Lan" : string.Empty))
            .ConfigureAwait(true);
    }
}
