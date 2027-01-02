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
using Nx.Contracts.Identity.Units;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Sessions;
using Nx.Socket.Omnichannel.Messages;
using Nx.Web.Pages.Omnichannel;
using Nx.Web.Pages.Organization;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.Screens;

/// <summary>The page numbers of the unit list and of the quick replies, which the browser holds whole.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "BL0006", Justification = "The pages under test are read through DomRenderer.")]
public sealed class ListPageNumbersTests : IAsyncLifetime, IDisposable
{
    private static readonly Guid s_self = Guid.CreateVersion7();

    private readonly FakeSocketSessionFactory _factory = new();
    private readonly List<AdminSession> _created = [];
    private readonly List<ServiceProvider> _providers = [];
    private DomRenderer? _page;

    // An answer held back until the page has drawn itself once without it.
    private TaskCompletionSource<(OpStatus, OrganizationUnitWire[])>? _unitsAnswer;
    private TaskCompletionSource<ListQuickRepliesOutcome>? _repliesAnswer;
    private Action? _answer;
    private HistoryNavigation _navigation = default!;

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
    public async Task Units_DrawFiftyAPage_AndEachLinkOfAUnitRemembersWhereTheListStood()
    {
        DomRenderer page = await this.ShowUnitsAsync("units?page=2", count: 60).ConfigureAwait(true);

        IReadOnlyList<DomNode> links = await LinksAsync(page).ConfigureAwait(true);

        Assert.Equal(10, links.Count);
        Assert.All(links, static a => Assert.EndsWith("?list-page=2", a.Attribute("href"), StringComparison.Ordinal));
    }

    [Fact]
    public async Task Units_APageAndAKindInTheAddress_AreShown_AndTravelWithTheLinks()
    {
        DomRenderer page = await this.ShowUnitsAsync("units?kind=3&size=20&page=2", count: 30).ConfigureAwait(true);

        IReadOnlyList<DomNode> links = await LinksAsync(page).ConfigureAwait(true);

        Assert.Equal(10, links.Count);
        Assert.EndsWith("?list-kind=3&list-size=20&list-page=2", links[0].Attribute("href"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task QuickReplies_DrawFiftyAPage_AndASearchLooksThroughAllWithoutEnteringTheAddress()
    {
        DomRenderer page = await this.ShowRepliesAsync("quick-replies?page=2", count: 60).ConfigureAwait(true);
        Assert.Equal(10, (await NamesAsync(page).ConfigureAwait(true)).Count);

        DomNode box = await page.ByIdAsync("quick-replies-search").ConfigureAwait(true);
        await page.RaiseAsync(box, "oninput", new ChangeEventArgs { Value = "Answer 005" }).ConfigureAwait(true);

        Assert.Equal(["Answer 005"], await NamesAsync(page).ConfigureAwait(true));
        Assert.Equal("quick-replies", this._navigation.Relative);
        Assert.DoesNotContain(this._navigation.Visited, static a => a.Contains("Answer", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Units_ThePageOfTheAddress_SurvivesTheWaitForTheUnits()
    {
        TaskCompletionSource<(OpStatus, OrganizationUnitWire[])> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        this._unitsAnswer = answer;

        DomRenderer page = await this.ShowUnitsAsync("units?page=2", count: 60).ConfigureAwait(true);

        Assert.Equal("units?page=2", this._navigation.Relative);
        Assert.Equal(10, (await LinksAsync(page).ConfigureAwait(true)).Count);
    }

    [Fact]
    public async Task QuickReplies_ThePageOfTheAddress_SurvivesTheWaitForTheReplies()
    {
        TaskCompletionSource<ListQuickRepliesOutcome> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        this._repliesAnswer = answer;

        DomRenderer page = await this.ShowRepliesAsync("quick-replies?page=2", count: 60).ConfigureAwait(true);

        Assert.Equal("quick-replies?page=2", this._navigation.Relative);
        Assert.Equal(10, (await NamesAsync(page).ConfigureAwait(true)).Count);
    }

    private static async Task<IReadOnlyList<DomNode>> LinksAsync(DomRenderer page)
        => [.. (await page.ByIdAsync("units-table").ConfigureAwait(true)).All().Where(static n => n.Tag == "a")];

    private static async Task<IReadOnlyList<string>> NamesAsync(DomRenderer page)
        => [.. (await page.ByIdAsync("quick-replies-table").ConfigureAwait(true)).All()
            .Where(static n => n.Tag == "td" && n.HasClass("cell-name")).Select(static n => n.Text.Trim())];

    private static string Number(int i) => i.ToString("000", System.Globalization.CultureInfo.InvariantCulture);

    private Task<DomRenderer> ShowUnitsAsync(string address, int count)
    {
        OrganizationUnitWire[] units = [.. Enumerable.Range(0, count).Select(static i => new OrganizationUnitWire
        {
            UnitId = Guid.CreateVersion7(),
            Kind = OrganizationUnitKind.Team,
            Name = "Team " + Number(i),
            RoomId = Guid.CreateVersion7(),
            MemberCount = 0,
        })];
        return this.ShowAsync<Units>(address, "units-table", [AdminPermissions.UnitManage], session =>
        {
            if (this._unitsAnswer is { } held)
            {
                _ = session.Units.ListOrganizationUnitsAsync(Arg.Any<CancellationToken>()).Returns(held.Task);
                this._answer = () => held.SetResult((OpStatus.Ok, units));
            }
            else
            {
                _ = session.Units.ListOrganizationUnitsAsync(Arg.Any<CancellationToken>()).Returns((OpStatus.Ok, units));
            }
        });
    }

    private Task<DomRenderer> ShowRepliesAsync(string address, int count)
    {
        QuickReplySnapshot[] replies = [.. Enumerable.Range(0, count).Select(static i => new QuickReplySnapshot(
            Guid.CreateVersion7(), QuickReplyScope.Organization, Guid.Empty, "a" + Number(i), "Answer " + Number(i), "Body", false, i, 100, []))];
        return this.ShowAsync<QuickReplies>(address, "quick-replies-table", ["*"], session =>
        {
            ListQuickRepliesOutcome outcome = new(OpStatus.Ok, replies);
            _ = session.QuickReplies.ListQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(this._repliesAnswer?.Task ?? Task.FromResult(outcome));
            if (this._repliesAnswer is { } held)
            {
                this._answer = () => held.SetResult(outcome);
            }
        });
    }

    private async Task<DomRenderer> ShowAsync<TPage>(string address, string table, string[] permissions, Action<ISocketSession> arrange)
        where TPage : IComponent
    {
        ISocketSession session = FakeSocketSessionFactory.NewSession();
        _ = session.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SessionAuthOutcome(
                OpStatus.Ok, IdentityAuthFailure.None, "nxs_rotated", Guid.CreateVersion7(), s_self, Guid.CreateVersion7(), "List keeper", permissions)));
        arrange(session);
        this._factory.Enqueue(session);

        AdminSession admin = await PortalPageHarness.SignInAsync(this._factory, s_self, new FakeTimeProvider()).ConfigureAwait(true);
        this._created.Add(admin);
        this._navigation = new HistoryNavigation(address);
        RecordingJs js = new();
        ServiceProvider provider = PortalPageHarness.Services(admin, new FakeTimeProvider(), this._navigation, js).BuildServiceProvider();
        this._providers.Add(provider);
        DomRenderer page = this._page = new DomRenderer(provider, js);
        // The showing ends only when the page has its answer.
        Task shown = page.ShowAsync<TPage>(new Dictionary<string, object?>());
        this._answer?.Invoke();
        await shown.ConfigureAwait(true);
        await PortalPageHarness.UntilAsync(async () => await page.FindAsync(static n => n.Tag == "td" && n.HasClass("cell-name")).ConfigureAwait(true) is not null
            && await page.FindAsync(n => n.Attribute("id") == table).ConfigureAwait(true) is not null).ConfigureAwait(true);
        return page;
    }
}
