// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Nx.Web.Components;
using Xunit;

namespace Nx.Web.Tests.Components;

/// <summary>The foot of a list, drawn by itself. Without resources a text is its key.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "BL0006", Justification = "The page under test is read through DomRenderer.")]
public sealed class PagerTests : IDisposable
{
    private readonly RecordingJs _js = new();
    private readonly List<int> _turned = [];
    private readonly List<int> _sized = [];
    private readonly ServiceProvider _services;
    private readonly DomRenderer _page;

    public PagerTests()
    {
        ServiceCollection services = new();
        _ = services.AddLogging();
        _ = services.AddLocalization();
        _ = services.AddSingleton<Microsoft.JSInterop.IJSRuntime>(this._js);
        this._services = services.BuildServiceProvider();
        this._page = new DomRenderer(this._services, this._js);
    }

    public void Dispose()
    {
        this._page.Dispose();
        this._services.Dispose();
    }

    [Theory]
    // Up to 20 entries: only their number. More, on one page: the range and the size, no page buttons.
    [InlineData(1, false, false)]
    [InlineData(20, false, false)]
    [InlineData(38, true, false)]
    [InlineData(51, true, true)]
    public async Task PageButtons_AreThereOnlyForMoreThanOnePage(int total, bool size, bool pages)
    {
        await this.ShowAsync(this.Numbers(1, total)).ConfigureAwait(true);

        IReadOnlyList<DomNode> nodes = await this._page.NodesAsync().ConfigureAwait(true);

        Assert.Equal(size, nodes.Any(static n => n.Tag == "select"));
        Assert.Equal(pages, nodes.Any(static n => n.HasClass("pager__pages")));
        Assert.Equal(pages, nodes.Any(static n => n.HasClass("pager__phone")));
        _ = Assert.Single(nodes, static n => n.Attribute("role") == "status");
    }

    [Fact]
    public async Task Nothing_IsDrawnForAnEmptyList()
    {
        await this.ShowAsync(this.Numbers(1, 0)).ConfigureAwait(true);

        Assert.DoesNotContain(await this._page.NodesAsync().ConfigureAwait(true), static n => n.HasClass("pager"));
    }

    [Fact]
    public async Task ThePageShown_IsTheOneItemMarkedCurrent_AndNumbersGiveThePage()
    {
        await this.ShowAsync(this.Numbers(5, 5120)).ConfigureAwait(true);

        IReadOnlyList<DomNode> nodes = await this._page.NodesAsync().ConfigureAwait(true);
        DomNode current = Assert.Single(nodes, static n => n.Attribute("aria-current") == "page");
        Assert.Equal("5", current.Text);
        Assert.Contains("201–250", nodes.Single(static n => n.HasClass("pager__range")).Text, StringComparison.Ordinal);
        // From ten pages on there is a field to jump.
        Assert.Contains(nodes, static n => n.HasClass("pager__jump"));

        await this._page.ClickAsync(nodes.Single(static n => n.HasClass("pager__page") && n.Text == "103")).ConfigureAwait(true);

        Assert.Equal([103], this._turned);
    }

    [Theory]
    [InlineData("999", 103)]
    [InlineData("0", 1)]
    [InlineData("-4", 1)]
    [InlineData("12", 12)]
    [InlineData("hai", null)]
    public async Task AJump_GoesToTheNearestPage(string typed, int? expected)
    {
        await this.ShowAsync(this.Numbers(5, 5120)).ConfigureAwait(true);
        DomNode field = (await this._page.NodesAsync().ConfigureAwait(true)).First(static n => n.Tag == "input");

        await this._page.RaiseAsync(field, "onchange", new ChangeEventArgs { Value = typed }).ConfigureAwait(true);

        Assert.Equal(expected is { } page ? [page] : [], this._turned);
    }

    [Fact]
    public async Task ASize_IsGivenToThePage()
    {
        await this.ShowAsync(this.Numbers(1, 5120)).ConfigureAwait(true);
        DomNode select = (await this._page.NodesAsync().ConfigureAwait(true)).Single(static n => n.Tag == "select");

        await this._page.RaiseAsync(select, "onchange", new ChangeEventArgs { Value = "100" }).ConfigureAwait(true);

        Assert.Equal([100], this._sized);
    }

    [Theory]
    [InlineData(200, true)]
    [InlineData(199, false)]
    public async Task WithMoreThanTheTotal_TheLimitIsSaidOnTheLastPageThereIs(int page, bool said)
    {
        Dictionary<string, object?> parameters = this.Numbers(page, 10_000);
        parameters[nameof(Pager.TotalIsMore)] = true;
        await this.ShowAsync(parameters).ConfigureAwait(true);

        IReadOnlyList<DomNode> nodes = await this._page.NodesAsync().ConfigureAwait(true);

        Assert.Contains("Pager_OfMoreThan", nodes.Single(static n => n.HasClass("pager__range")).Text, StringComparison.Ordinal);
        Assert.Equal(said, nodes.Any(static n => n.HasClass("pager__note")));
    }

    [Fact]
    public async Task AWaitingPage_StaysPressable_AndTheHeadOfTheListIsShownOnceTheNewOneIsThere()
    {
        await this.ShowAsync(this.Numbers(1, 5120)).ConfigureAwait(true);
        Dictionary<string, object?> waiting = this.Numbers(1, 5120);
        waiting[nameof(Pager.IsLoading)] = true;
        await this._page.SetAsync(waiting).ConfigureAwait(true);
        DomNode two = (await this._page.NodesAsync().ConfigureAwait(true)).Single(static n => n.HasClass("pager__page") && n.Text == "2");

        await this._page.ClickAsync(two).ConfigureAwait(true);
        await this._page.ClickAsync((await this._page.NodesAsync().ConfigureAwait(true))
            .Single(static n => n.HasClass("pager__page") && n.Text == "3")).ConfigureAwait(true);

        // The last press wins: both were heard.
        Assert.Equal([2, 3], this._turned);
        Assert.DoesNotContain("nxPager.show", this._js.Called);

        await this._page.SetAsync(this.Numbers(3, 5120)).ConfigureAwait(true);

        Assert.Single(this._js.Called, "nxPager.show");
    }

    [Fact]
    public async Task TwoDirections_SayTheWordsOfThePage_AndOfferTheWayBackOnlyBehindTheStart()
    {
        int older = 0;
        Dictionary<string, object?> parameters = new()
        {
            [nameof(Pager.Form)] = Pager.Kind.Directions,
            [nameof(Pager.PreviousText)] = "Newer",
            [nameof(Pager.NextText)] = "Older",
            [nameof(Pager.FirstText)] = "Newest",
            [nameof(Pager.HasNext)] = true,
            [nameof(Pager.Total)] = 10_000,
            [nameof(Pager.TotalIsMore)] = true,
            [nameof(Pager.Many)] = "entries",
            [nameof(Pager.OnNext)] = EventCallback.Factory.Create(this, () => older++),
        };
        await this.ShowAsync(parameters).ConfigureAwait(true);

        IReadOnlyList<DomNode> nodes = await this._page.NodesAsync().ConfigureAwait(true);
        Assert.Contains("Pager_MoreThan", nodes.Single(static n => n.HasClass("pager__range")).Text, StringComparison.Ordinal);
        Assert.DoesNotContain(nodes, static n => n.HasClass("pager__numbers"));
        Assert.DoesNotContain(nodes, static n => n.Tag == "button" && n.Text == "Newest");
        DomNode newer = nodes.Single(static n => n.HasClass("pager__page") && n.Attribute("aria-label") == "Newer");
        Assert.Equal("true", newer.Attribute("aria-disabled"));

        await this._page.ClickAsync(nodes.Single(static n => n.HasClass("pager__page") && n.Attribute("aria-label") == "Older")).ConfigureAwait(true);
        Assert.Equal(1, older);

        parameters[nameof(Pager.HasPrevious)] = true;
        parameters[nameof(Pager.FirstHref)] = "audit";
        await this._page.SetAsync(parameters).ConfigureAwait(true);

        Assert.Contains(await this._page.NodesAsync().ConfigureAwait(true), static n => n.Tag == "a" && n.Text == "Newest");
    }

    private Dictionary<string, object?> Numbers(int page, int total) => new()
    {
        [nameof(Pager.Form)] = Pager.Kind.Numbers,
        [nameof(Pager.Page)] = page,
        [nameof(Pager.IsLoading)] = false,
        [nameof(Pager.Total)] = total,
        [nameof(Pager.One)] = "person",
        [nameof(Pager.Many)] = "people",
        [nameof(Pager.ListId)] = "list",
        [nameof(Pager.PageChanged)] = EventCallback.Factory.Create<int>(this, this._turned.Add),
        [nameof(Pager.SizeChanged)] = EventCallback.Factory.Create<int>(this, this._sized.Add),
    };

    private Task ShowAsync(Dictionary<string, object?> parameters) => this._page.ShowAsync<Pager>(parameters);
}
