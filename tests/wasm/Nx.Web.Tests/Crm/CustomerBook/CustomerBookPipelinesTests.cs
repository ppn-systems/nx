// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using Nx.Socket.Omnichannel.Customers;
using Xunit;
using static Nx.Web.Tests.Crm.DealStagesFake;

namespace Nx.Web.Tests.Crm.CustomerBook;

/// <summary>The table of all customers of an organization with two pipelines whose steps have the same names.</summary>
[SuppressMessage("Usage", "BL0006", Justification = "DomRenderer is a renderer; disposing it names that type.")]
[SuppressMessage("Reliability", "CA2000", Justification = "The harness disposes every page it shows.")]
public sealed class CustomerBookPipelinesTests : CustomerBookHarness
{
    private DealPipelineSnapshot _support = default!;

    [Fact]
    public async Task TheStepColumn_AndTheStepFilter_NameThePipeline()
    {
        DomRenderer page = await this.ShowBookAsync(Reader, arrange: () =>
        {
            this._support = this.Data.AddSupport();
            this.Entries[1] = this.Minh with { StageId = this._support.Stages[0].StageId };
        }).ConfigureAwait(true);

        string table = (await page.ByIdAsync("book-table").ConfigureAwait(true)).Text;
        Assert.Contains("Bán hàng · Mới", table, StringComparison.Ordinal);
        Assert.Contains("Chăm sóc lại · Mới", table, StringComparison.Ordinal);

        await ClickAsync(page, "book-filter").ConfigureAwait(true);
        DomNode step = await page.ByIdAsync("book-step").ConfigureAwait(true);
        Assert.Equal(["Bán hàng", "Chăm sóc lại"], step.All().Where(static n => n.Tag == "optgroup").Select(static n => n.Attribute("label")));

        await TypeAsync(page, "book-step", this._support.Stages[0].StageId.ToString()).ConfigureAwait(true);
        Assert.Equal(this._support.Stages[0].StageId, this.LastAsked.StageId);
    }

    [Fact]
    public async Task SomebodysPipelineOfTheSameName_IsToldApartInTheTableAndItsFilter()
    {
        Guid theirs = Guid.CreateVersion7();
        DealStageSnapshot first = New with { StageId = Guid.CreateVersion7(), PipelineId = theirs };
        DomRenderer page = await this.ShowBookAsync(Reader, arrange: () =>
        {
            this.Data.Use(Sales([New]), new DealPipelineSnapshot(theirs, "Bán hàng", 1, false, Colleague, false, [], false, false, false, [first]));
            this.Entries[1] = this.Minh with { StageId = first.StageId };
        }).ConfigureAwait(true);

        Assert.Contains("Bán hàng (Pipeline_AMember) · Mới", (await page.ByIdAsync("book-table").ConfigureAwait(true)).Text, StringComparison.Ordinal);

        await ClickAsync(page, "book-filter").ConfigureAwait(true);
        DomNode step = await page.ByIdAsync("book-step").ConfigureAwait(true);
        Assert.Equal(["Bán hàng", "Bán hàng (Pipeline_AMember)"], step.All().Where(static n => n.Tag == "optgroup").Select(static n => n.Attribute("label")));
    }
}
