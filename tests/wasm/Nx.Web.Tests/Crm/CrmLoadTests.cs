// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Socket.Omnichannel.Accounts;
using Nx.Socket.Omnichannel.Conversations;
using Nx.Socket.Omnichannel.Customers;
using Nx.Web.Pages.Crm;
using Nx.Web.Tests.Crm.CustomerBook;
using Nx.Web.ViewModels.Screens.Crm;
using Nx.Web.ViewModels.Screens.Crm.CustomerBook;
using Xunit;
using static Nx.Web.Tests.Crm.DealStagesFake;

namespace Nx.Web.Tests.Crm;

/// <summary>The reads of the board, the tasks and the book while their answers are held back.</summary>
[SuppressMessage("Reliability", "CA2000", Justification = "The harness disposes every page it shows.")]
public sealed class CrmLoadTests : CustomerBookHarness
{
    private readonly List<(string Name, Action Answer)> _held = [];

    [Fact]
    public async Task TheBoardsReads_StartBeforeAnyIsAnswered()
    {
        await this.SignInAsync(Handler).ConfigureAwait(true);
        this.HoldTotals();
        this.HoldPages();
        this.HoldClosed();
        using CustomerListScreen screen = this.Screen();

        Task load = screen.LoadAsync(new CrmQuery(), CrmSurface.Board);

        await this.AskedAsync("totals", "page", "closed", "closed").ConfigureAwait(true);
        this.Answer();
        await load.ConfigureAwait(true);
        Assert.Equal(3, screen.Customers.Count);
    }

    [Fact]
    public async Task TheBooksReads_StartBeforeAnyIsAnswered()
    {
        await this.ArrangeBookAsync(Handler).ConfigureAwait(true);
        _ = this.Data.Deals.ListDealPipelinesAsync(default, default)
            .ReturnsForAnyArgs(_ => this.Hold("pipelines", new ListDealPipelinesOutcome(OpStatus.Ok, [])));
        _ = this.Data.Tags.ListTagsAsync(default, default).ReturnsForAnyArgs(_ => this.Hold("tags", new ListTagsOutcome(OpStatus.Ok, [this.Data.Tag])));
        _ = this.Session.ChannelAccounts.ListChannelAccountsAsync(default)
            .ReturnsForAnyArgs(_ => this.Hold("accounts", new ListChannelAccountsOutcome(OpStatus.Ok, [this.Account], false)));
        _ = this.Book.ListAsync(default!, default, default).ReturnsForAnyArgs(_ => this.Hold("book", Outcome(this.Entries)));
        using CustomerBookScreen screen = new(
            () => new CustomerBookClients(this.Book, this.Data.Deals, this.Data.Tags, this.Session.ChannelAccounts, this.Data.Contacts, this.Data.Conversations),
            new MemberNames(() => this.Data.Members, this.Admin.Can), new DealPipelineCatalog(() => Me), this.Admin.Can, this.Time);

        Task load = screen.LoadAsync(new CustomerBookQuery());

        await this.AskedAsync("pipelines", "tags", "accounts", "book").ConfigureAwait(true);
        this.Answer();
        await load.ConfigureAwait(true);
        Assert.Equal(2, screen.Customers.Count);
    }

    [Fact]
    public async Task TheFirstPage_ShowsWhileTheSecondWaits_AndAReloadKeepsEveryRow()
    {
        await this.SignInAsync(Handler).ConfigureAwait(true);
        this.PageTwice();
        using CustomerListScreen screen = this.Screen();

        Task load = screen.LoadAsync(new CrmQuery(), CrmSurface.Board);
        await this.AskedAsync("second").ConfigureAwait(true);
        Assert.True(screen is { IsLoaded: true, IsLoading: true, HasMore: true });
        Assert.Equal([this.Data.An, this.Data.Binh], screen.Customers);

        // A card moved meanwhile stays where it was put when the rest arrives.
        this.Data.PushDeal!(this.Data.An.Deal! with { StageId = Quote.StageId, Version = 2 });
        this.Answer();
        await load.ConfigureAwait(true);
        Assert.Equal(3, screen.Customers.Count);
        Assert.Equal(Quote.StageId, screen.Customers[0].Deal!.StageId);

        Task reload = screen.ReloadAsync();
        await this.AskedAsync("second").ConfigureAwait(true);
        Assert.Equal(3, screen.Customers.Count);
        this.Answer();
        await reload.ConfigureAwait(true);
    }

    [Fact]
    public async Task TheTasks_ShowTheFirstPage_OrASkeleton_WhileFurtherPagesWait()
    {
        await this.SignInAsync(Handler, "tasks").ConfigureAwait(true);

        this.PageTwice(first: [this.Data.An], second: [this.Data.Chi]);
        await this.WhileTheSecondPageWaitsAsync(nodes => Assert.Contains(nodes, n => n.Text.Contains(this.Data.An.DisplayName, StringComparison.Ordinal)))
            .ConfigureAwait(true);

        // A first page that holds no task of the member's must not read as "none", nor leave the page blank.
        this.PageTwice(first: [this.Data.Binh], second: [this.Data.An]);
        await this.WhileTheSecondPageWaitsAsync(static nodes =>
        {
            Assert.Contains(nodes, static n => n.HasClass("state--loading"));
            Assert.DoesNotContain(nodes, static n => n.Text.Contains("Crm_NoTasks", StringComparison.Ordinal));
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task AFurtherPageOfAnOlderFilter_NeverLands()
    {
        await this.SignInAsync(Handler).ConfigureAwait(true);
        _ = this.Data.Customers.ListCustomersAsync(default!, default, default).ReturnsForAnyArgs(call =>
            call.ArgAt<CustomerListQuery>(0).Mine ? Task.FromResult(new CustomerListOutcome(OpStatus.Ok, [this.Data.Chi], null))
            : call.ArgAt<CustomerPageKey?>(1) is null ? Task.FromResult(new CustomerListOutcome(
                OpStatus.Ok, [this.Data.An], new CustomerPageKey(this.Data.An.ContactId, true, 1)))
            : this.Hold("second", new CustomerListOutcome(OpStatus.Ok, [this.Data.Binh], null)));
        using CustomerListScreen screen = this.Screen();

        Task older = screen.LoadAsync(new CrmQuery(), CrmSurface.Board);
        await this.AskedAsync("second").ConfigureAwait(true);
        Assert.Equal([this.Data.An], screen.Customers);
        await screen.LoadAsync(new CrmQuery(Mine: true), CrmSurface.Board).ConfigureAwait(true);
        this.Answer();
        await older.ConfigureAwait(true);

        Assert.Equal([this.Data.Chi], screen.Customers);
    }

    [Fact]
    public async Task TheAnswersOfAnOlderFilter_NeverLand()
    {
        await this.SignInAsync(Handler).ConfigureAwait(true);
        this.HoldTotals();
        this.HoldClosed();
        _ = this.Data.Customers.ListCustomersAsync(default!, default, default).ReturnsForAnyArgs(call => this.Hold(
            "page",
            call.ArgAt<CustomerListQuery>(0).Mine
                ? new CustomerListOutcome(OpStatus.Ok, [this.Data.Chi], null)
                : new CustomerListOutcome(OpStatus.Ok, [this.Data.An], new CustomerPageKey(this.Data.An.ContactId, true, 1))));
        using CustomerListScreen screen = this.Screen();

        Task older = screen.LoadAsync(new CrmQuery(), CrmSurface.Board);
        await this.AskedAsync("totals", "page", "closed", "closed").ConfigureAwait(true);
        List<(string Name, Action Answer)> late = [.. this._held];
        this._held.Clear();
        Task newer = screen.LoadAsync(new CrmQuery(Mine: true), CrmSurface.Board);
        await this.AskedAsync("totals", "page", "closed", "closed").ConfigureAwait(true);
        this.Answer();
        await newer.ConfigureAwait(true);

        late.ForEach(static held => held.Answer());
        await older.ConfigureAwait(true);

        Assert.Equal([this.Data.Chi], screen.Customers);
        Assert.False(screen.HasMore);
    }

    private async Task WhileTheSecondPageWaitsAsync(Action<IReadOnlyList<DomNode>> assert)
    {
        DomRenderer page = new(this.Provider, this.Js);
        await using (page.ConfigureAwait(true))
        {
            Task shown = page.ShowAsync<Tasks>();
            await this.AskedAsync("second").ConfigureAwait(true);
            assert(await page.NodesAsync().ConfigureAwait(true));
            this.Answer();
            await shown.ConfigureAwait(true);
        }
    }

    private CustomerListScreen Screen()
        => new(
            () => this.Data.Customers, () => this.Data.Deals, () => this.Data.FollowUps,
            new MemberNames(() => this.Data.Members, this.Admin.Can), new DealPipelineCatalog(() => Me), this.Admin.Can, this.Time);

    private Task<T> Hold<T>(string name, T answer)
    {
        TaskCompletionSource<T> held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (this._held)
        {
            this._held.Add((name, () => held.SetResult(answer)));
        }

        return held.Task;
    }

    private void HoldTotals()
        => _ = this.Data.Customers.GetCustomerTotalsAsync(default, default, default, default)
            .ReturnsForAnyArgs(_ => this.Hold("totals", new CustomerTotalsOutcome(OpStatus.Ok, 3, 1, 1, 0, [], 0, 0, 0)));

    private void HoldClosed()
        => _ = this.Data.Customers.ListClosedDealsAsync(default!, default, default)
            .ReturnsForAnyArgs(_ => this.Hold("closed", new ClosedDealListOutcome(OpStatus.Ok, [], null)));

    private void HoldPages()
        => _ = this.Data.Customers.ListCustomersAsync(default!, default, default)
            .ReturnsForAnyArgs(_ => this.Hold("page", new CustomerListOutcome(OpStatus.Ok, this.Data.Rows, null)));

    // Two pages, of which the second waits.
    private void PageTwice(CustomerSnapshot[]? first = null, CustomerSnapshot[]? second = null)
        => _ = this.Data.Customers.ListCustomersAsync(default!, default, default).ReturnsForAnyArgs(call => call.ArgAt<CustomerPageKey?>(1) is null
            ? Task.FromResult(new CustomerListOutcome(OpStatus.Ok, first ?? [this.Data.An, this.Data.Binh], new CustomerPageKey(this.Data.Binh.ContactId, true, 1)))
            : this.Hold("second", new CustomerListOutcome(OpStatus.Ok, second ?? [this.Data.Chi], null)));

    // The screens go on from the pool, so what they ask next is waited for.
    private async Task AskedAsync(params string[] names)
    {
        Stopwatch watch = Stopwatch.StartNew();
        while (this.Held() is var held && !held.SequenceEqual(names.Order(StringComparer.Ordinal)))
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), "waiting: " + string.Join(", ", held));
            await Task.Delay(1).ConfigureAwait(true);
        }
    }

    private string[] Held()
    {
        lock (this._held)
        {
            return [.. this._held.Select(static h => h.Name).Order(StringComparer.Ordinal)];
        }
    }

    private void Answer()
    {
        (string Name, Action Answer)[] held;
        lock (this._held)
        {
            held = [.. this._held];
            this._held.Clear();
        }

        foreach ((string _, Action answer) in held)
        {
            answer();
        }
    }
}
