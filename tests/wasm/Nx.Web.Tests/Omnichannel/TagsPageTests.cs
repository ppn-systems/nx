// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Socket.Omnichannel.Conversations;
using Nx.Web.Pages.Omnichannel;
using Nx.Web.Tests.Crm;
using Nx.Web.ViewModels.Screens.Omnichannel;
using Xunit;

namespace Nx.Web.Tests.Omnichannel;

/// <summary>The tags page: a colour is also said in words, the archive is closed, and the quota shows only near it.</summary>
[SuppressMessage("Usage", "BL0006", Justification = "DomRenderer is a renderer; disposing it names that type.")]
[SuppressMessage("Reliability", "CA2000", Justification = "The harness disposes every page it renders.")]
public sealed class TagsPageTests : CrmHarness
{
    [Fact]
    public async Task ARow_SaysItsColourInWords_AndTheArchiveIsClosed()
    {
        TagSnapshot active = new(Guid.CreateVersion7(), "Khách quen", 0xFF1E88E5, 0, false);
        TagSnapshot archived = new(Guid.CreateVersion7(), "Cũ", 0xFF43A047, 1, true);

        DomRenderer page = await this.ShowTagsAsync([active, archived]).ConfigureAwait(true);

        DomNode table = await page.ByIdAsync("tags-table").ConfigureAwait(true);
        Assert.Contains("Khách quen", table.Text, StringComparison.Ordinal);
        Assert.Contains("Tags_Color_" + TagColor.Nearest(active.ColorArgb).Key, table.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Cũ", table.Text, StringComparison.Ordinal);
        DomNode block = await page.ByIdAsync("tags-archived").ConfigureAwait(true);
        Assert.Equal("details", block.Tag);
        Assert.Null(block.Attribute("open"));
        Assert.Contains("Cũ", block.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheEditor_NamesEveryColour()
    {
        DomRenderer page = await this.ShowTagsAsync([]).ConfigureAwait(true);

        await page.ClickAsync(await page.ByIdAsync("tags-new").ConfigureAwait(true)).ConfigureAwait(true);

        DomNode colors = Assert.Single(await page.NodesAsync().ConfigureAwait(true), static n => n.HasClass("color-grid"));
        Assert.All(TagColor.Palette, color => Assert.Contains("Tags_Color_" + color.Key, colors.Text, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(179, false)]
    [InlineData(180, true)]
    public async Task TheQuota_ShowsOnlyNearItsLimit(int count, bool shown)
    {
        List<TagSnapshot> tags = [.. Enumerable.Range(0, count).Select(static i => new TagSnapshot(Guid.CreateVersion7(), $"Thẻ {i}", 0xFF1E88E5, i, false))];

        DomRenderer page = await this.ShowTagsAsync(tags).ConfigureAwait(true);

        _ = await page.ByIdAsync("tags-table").ConfigureAwait(true);
        Assert.Equal(shown, await page.FindAsync(static n => n.Attribute("id") == "tags-quota").ConfigureAwait(true) is not null);
    }

    private Task<DomRenderer> ShowTagsAsync(IReadOnlyList<TagSnapshot> tags)
        => this.ShowAsync<Tags>(Lead, "tags", data => _ = data.Tags.ListTagsAsync(default, default)
            .ReturnsForAnyArgs(Task.FromResult(new ListTagsOutcome(OpStatus.Ok, [.. tags]))));
}
