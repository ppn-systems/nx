// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Socket.Identity;
using Nx.Socket.Storage;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.Pages;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests;

/// <summary>Which circles the real pages hold, and what showing them asks for.</summary>
[SuppressMessage("Reliability", "CA2000", Justification = "The harness disposes every page it rendered.")]
public sealed class PortraitPageTests : CrmHarness
{
    private const string Read = AdminPermissions.StaffRecordRead;
    private const string Directory = AdminPermissions.MemberRead;
    private const string Administer = AdminPermissions.MemberUpdate;

    private static readonly Guid s_lan = Guid.CreateVersion7();
    private static readonly Guid s_picture = Guid.CreateVersion7();

    private StaffFake _staff = default!;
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

        Assert.Equal([s_lan], Assert.Single(this.IdRequests()));
        _ = Assert.Single(this.Portraits.Loads);
        Assert.Empty(this.Session.StaffRecords.ReceivedCalls());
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
    public async Task SigningOut_ClearsWhatTheScriptHolds()
    {
        DomRenderer page = await this.OpenAsync<Members>([Read], "members").ConfigureAwait(true);
        _ = await this.Portraits.ShowAllAsync(page, "people-table").ConfigureAwait(true);
        this.Time.Advance(PortraitLoader.Dwell);

        await this.Admin.SignOutAsync().ConfigureAwait(true);

        Assert.Equal(1, this.Portraits.Clears);
        Assert.Empty(this.Portraits.Drawn);
    }

    private List<Guid[]> IdRequests()
        => [.. this.Session.Members.ReceivedCalls()
            .Where(static c => c.GetMethodInfo().Name == "GetMemberPicturesAsync")
            .Select(static c => ((IReadOnlyList<Guid>)c.GetArguments()[0]!).ToArray())];

    // The canvas of a circle is static markup, which the renderer keeps as text.
    private async Task<string[]> CircleTextsAsync(DomRenderer page)
        => [.. (await page.NodesAsync().ConfigureAwait(true)).Where(static n => n.HasClass("portrait")).Select(static n => n.Text.Split('<')[0].Trim())];

    private Task<DomRenderer> OpenRecordAsync(string[] nodes, bool linked)
    {
        this._record = Guid.CreateVersion7();
        return this.OpenAsync<StaffRecord>(
            nodes,
            StaffAddresses.Record(this._record, StaffAddresses.PersonalTab),
            parameters: new()
            {
                [nameof(StaffRecord.RecordIdText)] = this._record.ToString(),
                [nameof(StaffRecord.TabKey)] = StaffAddresses.PersonalTab,
            },
            arrange: () => this._staff[this._record] = StaffFake.Snapshot(this._record, "Lan Nguyen", linked ? s_lan : default, linked ? "Lan" : string.Empty));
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
        this._staff = new StaffFake(this.Session.StaffRecords) { Administers = nodes.Contains(Directory) && nodes.Contains(Administer) };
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
