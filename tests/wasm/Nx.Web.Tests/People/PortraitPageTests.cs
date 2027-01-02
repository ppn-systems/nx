// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Microsoft.AspNetCore.Components;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Socket.Identity.Members;
using Nx.Socket.Storage;
using Nx.Web.Pages.People;
using Nx.Web.Tests.Crm;
using Nx.Web.Tests.StaffRecords;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Screens.People;
using Nx.Web.ViewModels.Screens.StaffRecords;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.People;

/// <summary>Which circles the real pages hold, and what showing them asks for.</summary>
[SuppressMessage("Reliability", "CA2000", Justification = "The harness disposes every page it rendered.")]
public sealed class PortraitPageTests : CrmHarness
{
    private const string Read = AdminPermissions.StaffRecordRead;
    private const string Directory = AdminPermissions.MemberRead;
    private const string Administer = AdminPermissions.MemberUpdate;

    private static readonly Guid s_lan = Guid.CreateVersion7();
    private static readonly Guid s_picture = Guid.CreateVersion7();
    private static readonly Guid s_minh = Guid.CreateVersion7();
    private static readonly Guid s_second = Guid.CreateVersion7();

    private FakeStaffRecords _staff = default!;
    private Guid _record;

    [Fact]
    public async Task TheOneList_TakesThePictureFromItsRows_AndAsksForNoIds()
    {
        DomRenderer page = await this.OpenAsync<Members>([Read], "members", arrange: () => _ = this._staff.Add("Minh")).ConfigureAwait(true);

        IReadOnlyList<PortraitSighting> shown = await this.Portraits.ShowAllAsync(page, "people-table").ConfigureAwait(true);
        this.Time.Advance(PortraitLoader.Dwell);

        // Somebody without an account has initials and nothing to ask.
        PortraitSighting lan = Assert.Single(shown);
        Assert.Equal((s_lan, (Guid?)s_picture), (lan.Member, lan.Picture));
        Assert.Equal(s_picture, Assert.Single(this.Portraits.Loads).Picture);
        Assert.Empty(this.IdRequests());
        Assert.Contains("M", await this.CircleTextsAsync(page).ConfigureAwait(true));
    }

    [Fact]
    public async Task TheHeadOfAPerson_AsksForThatOnePictureId()
    {
        DomRenderer page = await this.OpenRecordAsync([Read], linked: true).ConfigureAwait(true);

        _ = await this.Portraits.ShowAllAsync(page, "person-head").ConfigureAwait(true);
        this.Time.Advance(PortraitLoader.Dwell);

        Assert.Equal([s_lan], Assert.Single(this.IdRequests()));
        Assert.Equal(s_picture, Assert.Single(this.Portraits.Loads).Picture);
    }

    [Fact]
    public async Task TheHeadOfAPersonWithoutAnAccount_ShowsInitials_AndSendsNothing()
    {
        DomRenderer page = await this.OpenRecordAsync([Read], linked: false).ConfigureAwait(true);

        Assert.Empty(await this.Portraits.ShowAllAsync(page, "person-head").ConfigureAwait(true));
        this.Time.Advance(PortraitLoader.Dwell);

        Assert.Equal(["LN"], await this.CircleTextsAsync(page).ConfigureAwait(true));
        Assert.Empty(this.IdRequests());
        Assert.Empty(this.Session.Storage.ReceivedCalls());
    }

    [Fact]
    public async Task WithoutStaffRights_TheAccountsHaveTheirPictures_AndTheStaffClientHearsNothing()
    {
        DomRenderer page = await this.OpenAsync<Members>([Directory, Administer], "members").ConfigureAwait(true);

        _ = await this.Portraits.ShowAllAsync(page, "members-table").ConfigureAwait(true);
        this.Time.Advance(PortraitLoader.Dwell);

        // The picture comes with the row, so no ids are asked for; of the staff client only the list is asked.
        Assert.Empty(this.IdRequests());
        Assert.Equal(s_picture, Assert.Single(this.Portraits.Loads).Picture);
        Assert.All(this.Session.StaffRecords.ReceivedCalls(), static c => Assert.Equal("ListPeopleAsync", c.GetMethodInfo().Name));
    }

    [Fact]
    public async Task AnErasedAccount_HasAQuestionMark_AndItsIdIsInNoRequest()
    {
        Guid erased = Guid.CreateVersion7();
        DomRenderer page = await this.OpenAsync<Members>(
            [Directory, Administer], "members",
            accounts: [new AdminMemberSnapshot(erased, string.Empty, string.Empty, MemberStatus.Disabled, false, [], 0, 1, 0)]).ConfigureAwait(true);

        Assert.Empty(await this.Portraits.ShowAllAsync(page, "members-table").ConfigureAwait(true));
        this.Time.Advance(PortraitLoader.Dwell);

        Assert.Equal(["?"], await this.CircleTextsAsync(page).ConfigureAwait(true));
        Assert.Empty(this.IdRequests());
    }

    [Fact]
    public async Task RowsOfTheNextPage_GetTheirPictures()
    {
        // Lan is on the first page and Minh on the second.
        DomRenderer page = await this.OpenAsync<Members>([Read], "members", arrange: () =>
        {
            this._staff.Accounts.Add(new AdminMemberSnapshot(s_minh, "Minh", "minh@acme.test", MemberStatus.Active, false, [], 0, 1, 0));
            this._staff.Pictures[s_minh] = s_second;
            for (int i = 0; i < PageState.DefaultSize - 1; i++)
            {
                _ = this._staff.Add("Lz" + i.ToString("00", System.Globalization.CultureInfo.InvariantCulture));
            }

            this._staff.ServeNumbered();
        }).ConfigureAwait(true);
        await this.ShowAndExpectAsync(page, "people-table", s_picture).ConfigureAwait(true);

        await page.ClickAsync((await page.FindAsync(static n => n.Tag is "button" or "a" && n.Text.Trim() == "2").ConfigureAwait(true))!).ConfigureAwait(true);

        await this.ShowAndExpectAsync(page, "people-table", s_picture, s_second).ConfigureAwait(true);
    }

    [Fact]
    public async Task RowsAFilterBrings_GetTheirPictures()
    {
        DomRenderer page = await this.OpenAsync<Members>([Read], "members", arrange: this.TwoPages).ConfigureAwait(true);
        await this.ShowAndExpectAsync(page, "people-table", s_picture).ConfigureAwait(true);

        // Only the second person has a name with an "i".
        // The handler ends only once the typing pause is over.
        Task typing = page.RaiseAsync(await page.ByIdAsync("people-search").ConfigureAwait(true), "oninput", new ChangeEventArgs { Value = "Minh" });
        this.Time.Advance(MemberSearch.Debounce);
        await typing.ConfigureAwait(true);

        await this.ShowAndExpectAsync(page, "people-table", s_picture, s_second).ConfigureAwait(true);
    }

    [Fact]
    public async Task TheSecondPageOfTheSearchForAManager_GetsItsPictures()
    {
        // The record being edited is on the first page too, and is not offered.
        DomRenderer page = await this.OpenRecordAsync([Read, AdminPermissions.StaffRecordManage], linked: false, StaffRoutes.WorkTab, () =>
        {
            this.TwoPages();
            this._staff.PageSize = 2;
        }).ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("staff-work-edit").ConfigureAwait(true)).ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("sw-manager-pick").ConfigureAwait(true)).ConfigureAwait(true);
        await this.ShowAndExpectAsync(page, "pp-results", s_picture).ConfigureAwait(true);

        DomNode pager = (await page.FindAsync(static n => n.HasClass("pager")).ConfigureAwait(true))!;
        await page.ClickAsync(pager.All().First(static n => n.Tag == "button")).ConfigureAwait(true);

        await this.ShowAndExpectAsync(page, "pp-results", s_picture, s_second).ConfigureAwait(true);
    }

    [Fact]
    public async Task SigningOut_ClearsWhatTheScriptHolds()
    {
        DomRenderer page = await this.OpenAsync<Members>([Read], "members").ConfigureAwait(true);
        _ = await this.Portraits.ShowAllAsync(page, "people-table").ConfigureAwait(true);
        this.Time.Advance(PortraitLoader.Dwell);

        await this.Admin.SignOutAsync().ConfigureAwait(true);

        Assert.Equal(1, this.Portraits.Clears);
        Assert.Empty(this.Portraits.Drawn);
    }

    // Two people with a picture, one on each page of one row.
    private void TwoPages()
    {
        this._staff.PageSize = 1;
        this._staff.Accounts.Add(new AdminMemberSnapshot(s_minh, "Minh", "minh@acme.test", MemberStatus.Active, false, [], 0, 1, 0));
        this._staff.Pictures[s_minh] = s_second;
    }

    private async Task ShowAndExpectAsync(DomRenderer page, string container, params Guid[] pictures)
    {
        _ = await this.Portraits.ShowAllAsync(page, container).ConfigureAwait(true);
        this.Time.Advance(PortraitLoader.Dwell);

        Assert.Equal(pictures, this.Portraits.Loads.Select(static l => l.Picture));
    }

    private List<Guid[]> IdRequests()
        => [.. this.Session.Members.ReceivedCalls()
            .Where(static c => c.GetMethodInfo().Name == "GetMemberPicturesAsync")
            .Select(static c => ((IReadOnlyList<Guid>)c.GetArguments()[0]!).ToArray())];

    // The canvas of a circle is static markup, which the renderer keeps as text.
    private async Task<string[]> CircleTextsAsync(DomRenderer page)
        => [.. (await page.NodesAsync().ConfigureAwait(true)).Where(static n => n.HasClass("portrait")).Select(static n => n.Text.Split('<')[0].Trim())];

    private Task<DomRenderer> OpenRecordAsync(string[] nodes, bool linked, string tab = StaffRoutes.PersonalTab, Action? arrange = null)
    {
        this._record = Guid.CreateVersion7();
        return this.OpenAsync<StaffRecord>(
            nodes,
            StaffRoutes.Record(this._record, tab),
            parameters: new()
            {
                [nameof(StaffRecord.RecordIdText)] = this._record.ToString(),
                [nameof(StaffRecord.TabKey)] = tab,
            },
            arrange: () =>
            {
                this._staff[this._record] = FakeStaffRecords.Snapshot(this._record, "Lan Nguyen", linked ? s_lan : default, linked ? "Lan" : string.Empty);
                arrange?.Invoke();
            });
    }

    private async Task<DomRenderer> OpenAsync<TPage>(
        string[] nodes,
        string address,
        IReadOnlyList<AdminMemberSnapshot>? accounts = null,
        Dictionary<string, object?>? parameters = null,
        Action? arrange = null)
        where TPage : Microsoft.AspNetCore.Components.IComponent
    {
        this.Storage = new StorageOptions { Origin = "https://store.example.com" };
        await this.SignInAsync(nodes, address).ConfigureAwait(true);
        this._staff = new FakeStaffRecords(this.Session.StaffRecords) { Administers = nodes.Contains(Directory) && nodes.Contains(Administer) };
        this._staff.Pictures[s_lan] = s_picture;
        IReadOnlyList<AdminMemberSnapshot> members =
            accounts ?? [new AdminMemberSnapshot(s_lan, "Lan", "account@acme.test", MemberStatus.Active, false, [], 0, 1, 0)];
        if (nodes.Contains(Directory) || accounts is null)
        {
            this._staff.Accounts.AddRange(members);
        }

        _ = this.Session.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, members)));
        _ = this.Session.Roles.ListOrganizationRolesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, Array.Empty<Nx.Contracts.Identity.Roles.OrganizationRoleDefinitionWire>())));
        _ = this.Session.Members.GetMemberPicturesAsync(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, (IReadOnlyDictionary<Guid, Guid>)new Dictionary<Guid, Guid> { [s_lan] = s_picture })));
        _ = this.Session.Storage.RequestObjectDownloadLinkAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ObjectDownloadLinkOutcome(OpStatus.Ok, "https://store.example.com/object")));
        arrange?.Invoke();
        return await this.RenderAsync<TPage>(parameters).ConfigureAwait(true);
    }
}
