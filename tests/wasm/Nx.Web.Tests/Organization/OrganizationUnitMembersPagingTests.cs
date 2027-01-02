// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Sessions;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Members;
using Nx.Socket.Identity.Sessions;
using Nx.Web.Pages.Organization;
using Nx.Web.Tests.Access;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.Organization;

/// <summary>The page numbers of the unit page: the browser holds everybody, and only the shown part is drawn.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "BL0006", Justification = "The page under test is read through DomRenderer.")]
public sealed class OrganizationUnitMembersPagingTests : IAsyncLifetime, IDisposable
{
    private static readonly Guid s_self = Guid.CreateVersion7();
    private static readonly Guid s_unit = Guid.CreateVersion7();
    private static readonly string s_path = "units/" + s_unit;

    private readonly FakeSocketSessionFactory _factory = new();
    private readonly List<AdminSession> _created = [];
    private readonly List<ServiceProvider> _providers = [];
    private Guid[] _ids = [];
    private Nx.Socket.Identity.Abstractions.IOrganizationUnitSocketClient _units = default!;
    private DomRenderer? _page;
    private LockedHistoryNavigation _navigation = default!;

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (ServiceProvider provider in this._providers)
        {
            await provider.DisposeAsync().ConfigureAwait(false);
        }

        foreach (AdminSession admin in this._created)
        {
            await admin.DisposeAsync().ConfigureAwait(false);
        }
    }

    public void Dispose() => this._page?.Dispose();

    [Fact]
    public async Task FiveThousandMembers_DrawFiftyOfThemAndFiftyToAdd()
    {
        await this.ShowAsync(assigned: 5000, others: 5000).ConfigureAwait(true);
        DomRenderer page = this._page!;

        Assert.Equal(50, (await RowsAsync(page, "unit-members-assigned").ConfigureAwait(true)).Count);
        await page.ClickAsync(await page.ByIdAsync("unit-members-add").ConfigureAwait(true)).ConfigureAwait(true);
        Assert.Equal(50, (await RowsAsync(page, "unit-members-candidates").ConfigureAwait(true)).Count);
    }

    [Fact]
    public async Task BackAfterTwoPageChanges_ShowsThePagesBefore_AndLoadsTheUnitNoMore()
    {
        await this.ShowAsync(assigned: 160, others: 0).ConfigureAwait(true);
        DomRenderer page = this._page!;

        await this.FollowAsync(page, "2").ConfigureAwait(true);
        await this.FollowAsync(page, "3").ConfigureAwait(true);
        Assert.Equal(s_path + "?page=3", this._navigation.Relative);
        Assert.Equal("Member 100", (await RowsAsync(page, "unit-members-assigned").ConfigureAwait(true))[0]);

        await page.Dispatcher.InvokeAsync(this._navigation.Back).ConfigureAwait(true);
        Assert.Equal("Member 050", (await RowsAsync(page, "unit-members-assigned").ConfigureAwait(true))[0]);
        await page.Dispatcher.InvokeAsync(this._navigation.Back).ConfigureAwait(true);
        Assert.Equal("Member 000", (await RowsAsync(page, "unit-members-assigned").ConfigureAwait(true))[0]);

        _ = await this._units.Received(1).ListOrganizationUnitMembersAsync(s_unit, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task ADraftOverTwoPages_SavesBoth()
    {
        await this.ShowAsync(assigned: 60, others: 0).ConfigureAwait(true);
        DomRenderer page = this._page!;

        await page.ClickAsync(await FirstRemoveAsync(page).ConfigureAwait(true)).ConfigureAwait(true);
        await this.FollowAsync(page, "2").ConfigureAwait(true);
        await page.ClickAsync(await FirstRemoveAsync(page).ConfigureAwait(true)).ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("unit-members-save").ConfigureAwait(true)).ConfigureAwait(true);

        // The second page of what is left starts one person later than it did before the first removal.
        _ = await this._units.Received(1).ChangeOrganizationUnitMembersAsync(
            s_unit,
            Arg.Is<Guid[]>(static add => add.Length == 0),
            Arg.Is<Guid[]>(remove => remove.Order().SequenceEqual(new[] { this._ids[0], this._ids[51] }.Order())),
            Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task RemovingTheOnlyPersonOfTheLastPage_ShowsThePageBefore_AndTheAddressFollows()
    {
        await this.ShowAsync(assigned: 51, others: 0, query: "?page=2").ConfigureAwait(true);
        DomRenderer page = this._page!;
        Assert.Equal(["Member 050"], await RowsAsync(page, "unit-members-assigned").ConfigureAwait(true));

        await page.ClickAsync(await FirstRemoveAsync(page).ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Equal(50, (await RowsAsync(page, "unit-members-assigned").ConfigureAwait(true)).Count);
        Assert.Equal(s_path, this._navigation.Relative);
    }

    [Fact]
    public async Task APageFarPastTheEnd_ShowsTheLastPageThereIs()
    {
        await this.ShowAsync(assigned: 120, others: 0, query: "?page=99999").ConfigureAwait(true);
        DomRenderer page = this._page!;

        Assert.Equal("Member 100", (await RowsAsync(page, "unit-members-assigned").ConfigureAwait(true))[0]);
        Assert.Equal(s_path + "?page=3", this._navigation.Relative);
    }

    [Fact]
    public async Task ASearch_LooksThroughEverybody_StartsAtPageOne_AndNeverEntersTheAddress()
    {
        await this.ShowAsync(assigned: 160, others: 0, query: "?page=2").ConfigureAwait(true);
        DomRenderer page = this._page!;
        DomNode box = await page.ByIdAsync("unit-members-filter").ConfigureAwait(true);

        // The person stands on the third page.
        await page.RaiseAsync(box, "oninput", new ChangeEventArgs { Value = "Member 13" }).ConfigureAwait(true);

        Assert.Equal(
            ["Member 130", "Member 131", "Member 132", "Member 133", "Member 134", "Member 135", "Member 136", "Member 137", "Member 138", "Member 139"],
            await RowsAsync(page, "unit-members-assigned").ConfigureAwait(true));
        Assert.Equal(s_path, this._navigation.Relative);
        Assert.DoesNotContain(this._navigation.Visited, static a => a.Contains("Member", StringComparison.OrdinalIgnoreCase));
        _ = await this._units.Received(1).ListOrganizationUnitMembersAsync(s_unit, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task WhatASearchFound_IsDrawnFiftyAtATime_WithoutPageNumbers()
    {
        OrganizationMemberSnapshot[] found = [.. Enumerable.Range(0, 60).Select(static i => new OrganizationMemberSnapshot(Guid.CreateVersion7(), Name(i), i + "@x.test"))];
        await this.ShowAsync(assigned: 0, others: 0, found: found).ConfigureAwait(true);
        DomRenderer page = this._page!;
        await page.ClickAsync(await page.ByIdAsync("unit-members-add").ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Equal(50, (await RowsAsync(page, "unit-members-candidates").ConfigureAwait(true)).Count);
        Assert.DoesNotContain(await page.NodesAsync().ConfigureAwait(true), static n => n.HasClass("pager__pages"));

        await page.ClickAsync(await page.ByIdAsync("unit-members-more").ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Equal(60, (await RowsAsync(page, "unit-members-candidates").ConfigureAwait(true)).Count);
    }

    [Theory]
    [InlineData("", "units")]
    [InlineData("?list-kind=3&list-page=2", "units?kind=3&page=2")]
    [InlineData("?list-page=Nguyen&list-name=5", "units")]
    public async Task TheWayBack_LeadsWhereTheListOfUnitsStood(string query, string expected)
    {
        await this.ShowAsync(assigned: 1, others: 0, query: query).ConfigureAwait(true);

        DomNode back = (await this._page!.NodesAsync().ConfigureAwait(true)).Single(static n => n.HasClass("back-link"));

        Assert.Equal(expected, back.Attribute("href"));
    }

    [Fact]
    public async Task LeavingWithChanges_Asks_ButNotForAnotherPageOfTheUnit_NorAfterSaving()
    {
        await this.ShowAsync(assigned: 60, others: 0).ConfigureAwait(true);
        DomRenderer page = this._page!;
        await page.ClickAsync(await FirstRemoveAsync(page).ConfigureAwait(true)).ConfigureAwait(true);

        // Another page of the same unit keeps the draft and asks nothing.
        await this.FollowAsync(page, "2").ConfigureAwait(true);
        Assert.Equal(s_path + "?page=2", this._navigation.Relative);
        Assert.Null(await QuestionAsync(page).ConfigureAwait(true));

        await this.GoAsync(page, "units").ConfigureAwait(true);
        DomNode question = (await QuestionAsync(page).ConfigureAwait(true))!;
        Assert.Equal(s_path + "?page=2", this._navigation.Relative);
        await page.ClickAsync(question.All().First(static n => n.Has("data-dialog-cancel"))).ConfigureAwait(true);
        Assert.Null(await QuestionAsync(page).ConfigureAwait(true));
        Assert.Equal(s_path + "?page=2", this._navigation.Relative);

        await page.ClickAsync(await page.ByIdAsync("unit-members-save").ConfigureAwait(true)).ConfigureAwait(true);
        await this.GoAsync(page, "units").ConfigureAwait(true);

        Assert.Null(await QuestionAsync(page).ConfigureAwait(true));
        Assert.Equal("units", this._navigation.Relative);
    }

    [Fact]
    public async Task ThePeopleTickedInThePicker_AreAddedTogether_AndWaitToBeSaved()
    {
        await this.ShowAsync(assigned: 1, others: 3).ConfigureAwait(true);
        DomRenderer page = this._page!;
        await page.ClickAsync(await page.ByIdAsync("unit-members-add").ConfigureAwait(true)).ConfigureAwait(true);

        foreach (int box in new[] { 0, 1 })
        {
            DomNode tick = (await page.ByIdAsync("unit-members-candidates").ConfigureAwait(true)).All().Where(static n => n.HasClass("act-pick")).ElementAt(box);
            await page.RaiseAsync(tick, "onchange", new ChangeEventArgs { Value = true }).ConfigureAwait(true);
        }

        // Nothing is in the list before the choice is confirmed.
        _ = Assert.Single(await RowsAsync(page, "unit-members-assigned").ConfigureAwait(true));
        await page.ClickAsync(await page.ByIdAsync("unit-members-confirm").ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Equal(3, (await RowsAsync(page, "unit-members-assigned").ConfigureAwait(true)).Count);
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "unit-members-picker").ConfigureAwait(true));
        Assert.NotNull(await page.FindAsync(static n => n.Attribute("id") == "unit-members-save-bar").ConfigureAwait(true));

        await page.ClickAsync(await page.ByIdAsync("unit-members-discard").ConfigureAwait(true)).ConfigureAwait(true);

        _ = Assert.Single(await RowsAsync(page, "unit-members-assigned").ConfigureAwait(true));
        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "unit-members-save-bar").ConfigureAwait(true));
        _ = await this._units.DidNotReceiveWithAnyArgs().ChangeOrganizationUnitMembersAsync(default, default!, default!, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task LeavingWithPeopleTickedInThePicker_Asks()
    {
        await this.ShowAsync(assigned: 1, others: 3).ConfigureAwait(true);
        DomRenderer page = this._page!;
        await page.ClickAsync(await page.ByIdAsync("unit-members-add").ConfigureAwait(true)).ConfigureAwait(true);
        DomNode tick = (await page.ByIdAsync("unit-members-candidates").ConfigureAwait(true)).All().First(static n => n.HasClass("act-pick"));
        await page.RaiseAsync(tick, "onchange", new ChangeEventArgs { Value = true }).ConfigureAwait(true);

        await this.GoAsync(page, "units").ConfigureAwait(true);

        Assert.NotNull(await QuestionAsync(page).ConfigureAwait(true));
        Assert.StartsWith(s_path, this._navigation.Relative, StringComparison.Ordinal);
    }

    private static Task<DomNode?> QuestionAsync(DomRenderer page) => page.FindAsync(static n => n.Attribute("role") == "alertdialog");

    private Task GoAsync(DomRenderer page, string address) => page.Dispatcher.InvokeAsync(() => this._navigation.NavigateTo(address));

    private static string Name(int i) => "Member " + i.ToString("000", System.Globalization.CultureInfo.InvariantCulture);

    private static async Task<IReadOnlyList<string>> RowsAsync(DomRenderer page, string table)
        => [.. (await page.ByIdAsync(table).ConfigureAwait(true)).All()
            .Where(static n => n.Tag == "td" && n.HasClass("cell-name")).Select(static n => n.Text.Trim())];

    private static async Task<DomNode> FirstRemoveAsync(DomRenderer page)
        => (await page.ByIdAsync("unit-members-assigned").ConfigureAwait(true)).All().First(static n => n.HasClass("act-remove"));

    // A page number is a link: the browser follows it.
    private async Task FollowAsync(DomRenderer page, string number)
    {
        DomNode link = (await page.NodesAsync().ConfigureAwait(true)).Single(n => n.Tag == "a" && n.HasClass("pager__page") && n.Text == number);
        await page.Dispatcher.InvokeAsync(() => this._navigation.NavigateTo(link.Attribute("href")!)).ConfigureAwait(true);
    }

    private async Task ShowAsync(int assigned, int others, string query = "", OrganizationMemberSnapshot[]? found = null)
    {
        this._ids = [.. Enumerable.Range(0, assigned + others).Select(static _ => Guid.CreateVersion7())];
        IReadOnlyList<AdminMemberSnapshot> directory = [.. this._ids.Select(static (id, i) =>
            new AdminMemberSnapshot(id, Name(i), i + "@x.test", MemberStatus.Active, false, [], 0, 0, 0))];
        string[] permissions = found is null
            ? [AdminPermissions.UnitManage, AdminPermissions.MemberRead, AdminPermissions.MemberUpdate]
            : [AdminPermissions.UnitManage, AdminPermissions.MemberRead];
        ISocketSession session = FakeSocketSessionFactory.NewSession();
        _ = session.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SessionAuthOutcome(
                OpStatus.Ok, IdentityAuthFailure.None, "nxs_rotated", Guid.CreateVersion7(), s_self, Guid.CreateVersion7(), "Unit keeper", permissions)));
        _ = session.Units.ListOrganizationUnitMembersAsync(s_unit, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, this._ids.Take(assigned).ToArray())));
        _ = session.Units.ChangeOrganizationUnitMembersAsync(Arg.Any<Guid>(), Arg.Any<Guid[]>(), Arg.Any<Guid[]>(), Arg.Any<CancellationToken>())
            .Returns((OpStatus.Ok, 0, 2));
        _ = session.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns((OpStatus.Ok, directory));
        _ = session.Members.SearchOrganizationMembersAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new MemberSearchSnapshot(OpStatus.Ok, found ?? [], false, string.Empty, Guid.Empty)));
        this._factory.Enqueue(session);
        this._units = session.Units;

        AdminSession admin = await PortalPageHarness.SignInAsync(this._factory, s_self, new FakeTimeProvider()).ConfigureAwait(true);
        this._created.Add(admin);
        this._navigation = new LockedHistoryNavigation(s_path + query);
        RecordingJs js = new();
        ServiceCollection services = PortalPageHarness.Services(admin, new FakeTimeProvider(), this._navigation, js);
        ServiceProvider provider = services.BuildServiceProvider();
        this._providers.Add(provider);
        DomRenderer page = this._page = new DomRenderer(provider, js);
        await page.ShowAsync<UnitMembers>(new Dictionary<string, object?> { [nameof(UnitMembers.UnitId)] = s_unit }).ConfigureAwait(true);
        await PortalPageHarness.UntilAsync(async () => await page.FindAsync(static n => n.Attribute("id") == "unit-members-assigned").ConfigureAwait(true) is not null)
            .ConfigureAwait(true);
    }
}
