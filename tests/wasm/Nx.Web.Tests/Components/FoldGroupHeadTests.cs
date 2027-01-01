// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Nx.Web.Components;
using Nx.Web.ViewModels.Screens;
using Xunit;

namespace Nx.Web.Tests.Components;

/// <summary>"Thu gọn tất cả" in the head of a page. Without resources a text is its key.</summary>
public sealed class FoldGroupHeadTests : IAsyncDisposable
{
    private readonly ServiceProvider _services = new ServiceCollection()
        .AddLogging()
        .AddLocalization()
        .AddSingleton(new PageFolds())
        .BuildServiceProvider();

    public ValueTask DisposeAsync() => _services.DisposeAsync();

    [Fact]
    public async Task TheButtonStandsInTheHead_AndLeavesItWithItsParts()
    {
        using DomRenderer page = new(_services, new RecordingJs());
        await page.ShowAsync<Host>(new() { [nameof(Host.Parts)] = 3 }).ConfigureAwait(true);

        DomNode head = await page.ByIdAsync("head").ConfigureAwait(true);
        _ = Assert.Single(head.All(), static n => n.HasClass("act-fold-all"));
        Assert.Null(await page.FindAsync(static n => n.HasClass("fold-all")).ConfigureAwait(true));

        await page.SetAsync(new() { [nameof(Host.Parts)] = 2 }).ConfigureAwait(true);
        Assert.Null(await page.FindAsync(static n => n.HasClass("act-fold-all")).ConfigureAwait(true));

        await page.SetAsync(new() { [nameof(Host.Parts)] = 4 }).ConfigureAwait(true);
        Assert.NotNull(await page.FindAsync(static n => n.HasClass("act-fold-all")).ConfigureAwait(true));

        await page.SetAsync(new() { [nameof(Host.Parts)] = 0 }).ConfigureAwait(true);
        Assert.Null(await page.FindAsync(static n => n.HasClass("act-fold-all")).ConfigureAwait(true));
    }

    // A page with a head and its parts; with none the whole group is gone.
    [SuppressMessage("Performance", "CA1812", Justification = "The renderer creates it.")]
    private sealed class Host : ComponentBase
    {
        [Parameter] public int Parts { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenElement(0, "div");
            builder.AddAttribute(1, "id", "head");
            if (this.Parts > 0)
            {
                builder.OpenComponent<FoldGroup>(2);
                builder.AddComponentParameter(3, nameof(FoldGroup.Head), (RenderFragment<RenderFragment?>)(button => b => b.AddContent(0, button)));
                builder.AddComponentParameter(4, nameof(FoldGroup.ChildContent), (RenderFragment)this.Folds);
                builder.CloseComponent();
            }

            builder.CloseElement();
        }

        private void Folds(RenderTreeBuilder builder)
        {
            foreach (int i in Enumerable.Range(0, this.Parts))
            {
                string kind = "part." + i.ToString(CultureInfo.InvariantCulture);
                builder.OpenComponent<Fold>(0);
                builder.SetKey(kind);
                builder.AddComponentParameter(1, nameof(Fold.Kind), kind);
                builder.AddComponentParameter(2, nameof(Fold.Title), kind);
                builder.CloseComponent();
            }
        }
    }
}
