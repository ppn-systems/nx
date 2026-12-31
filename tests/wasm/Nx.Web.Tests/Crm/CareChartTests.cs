// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using NSubstitute;
using Nx.Web.Components.Crm;
using Xunit;

namespace Nx.Web.Tests.Crm;

/// <summary>The chart of the figures page: one day is a number, and a day's value is read without a pointer.</summary>
[SuppressMessage("Usage", "BL0006", Justification = "DomRenderer is a renderer; disposing it names that type.")]
public sealed class CareChartTests
{
    [Fact]
    public async Task OneDay_IsANumber_AndNoChart()
    {
        ServiceProvider services = Services();
        await using System.Runtime.CompilerServices.ConfiguredAsyncDisposable provider = services.ConfigureAwait(true);
        DomRenderer page = new(services, Substitute.For<IJSRuntime>());
        await using System.Runtime.CompilerServices.ConfiguredAsyncDisposable scope = page.ConfigureAwait(true);

        await ShowAsync(page, new CareChart.CareChartPoint("08/03", 7, "7")).ConfigureAwait(true);

        IReadOnlyList<DomNode> nodes = await page.NodesAsync().ConfigureAwait(true);
        Assert.Equal("7", nodes.Single(static n => n.HasClass("figure")).Text.Trim());
        Assert.DoesNotContain(nodes, static n => n.Tag is "svg" or "button");
    }

    [Fact]
    public async Task ADaysValue_IsSaidByItsBar_WithoutAPointer()
    {
        ServiceProvider services = Services();
        await using System.Runtime.CompilerServices.ConfiguredAsyncDisposable provider = services.ConfigureAwait(true);
        DomRenderer page = new(services, Substitute.For<IJSRuntime>());
        await using System.Runtime.CompilerServices.ConfiguredAsyncDisposable scope = page.ConfigureAwait(true);
        await ShowAsync(page, new CareChart.CareChartPoint("08/03", 7, "7"), new CareChart.CareChartPoint("09/03", 3, "3")).ConfigureAwait(true);

        IReadOnlyList<DomNode> bars = await BarsAsync(page).ConfigureAwait(true);
        Assert.Equal(["08/03: 7", "09/03: 3"], bars.Select(static b => b.Attribute("aria-label")));
        // One stop for Tab, on the last day; the arrows go from there.
        Assert.Equal(["-1", "0"], bars.Select(static b => b.Attribute("tabindex")));

        await page.RaiseAsync(bars[0], "onfocus", new FocusEventArgs()).ConfigureAwait(true);

        Assert.Equal("08/03: 7", (await page.FindAsync(static n => n.HasClass("chart__readout")).ConfigureAwait(true))!.Text.Trim());

        await page.ClickAsync((await BarsAsync(page).ConfigureAwait(true))[1]).ConfigureAwait(true);

        Assert.Equal("09/03: 3", (await page.FindAsync(static n => n.HasClass("chart__readout")).ConfigureAwait(true))!.Text.Trim());
    }

    private static async Task<IReadOnlyList<DomNode>> BarsAsync(DomRenderer page)
        => [.. (await page.NodesAsync().ConfigureAwait(false)).Where(static n => n.HasClass("chart__col"))];

    private static Task ShowAsync(DomRenderer page, params CareChart.CareChartPoint[] points)
        => page.ShowAsync<CareChart>(new Dictionary<string, object?>
        {
            [nameof(CareChart.Points)] = points,
            [nameof(CareChart.Caption)] = "Tin trả lời",
        });

    private static ServiceProvider Services()
    {
        ServiceCollection services = new();
        _ = services.AddLogging();
        _ = services.AddLocalization(static options => options.ResourcesPath = string.Empty);
        return services.BuildServiceProvider();
    }
}
