// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Socket.Omnichannel.Accounts;
using Nx.Socket.Omnichannel.Customers;
using Nx.Web.Pages.Crm;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.Crm;

/// <summary>The figures on a phone: the period is said beside "Lọc" and the table of agents is ordered behind it.</summary>
[SuppressMessage("Usage", "BL0006", Justification = "DomRenderer is a renderer; disposing it names that type.")]
[SuppressMessage("Reliability", "CA2000", Justification = "The harness disposes every page it renders.")]
public sealed class StatisticsPageTests : CrmHarness
{
    [Fact]
    public async Task TheChosenPeriod_IsSaid_OutsideTheFilters()
    {
        DomRenderer page = await this.OpenAsync().ConfigureAwait(true);
        Assert.Equal("Stats_Period_Week", (await page.ByIdAsync("stats-period-now").ConfigureAwait(true)).Text.Trim());

        DomNode month = (await page.NodesAsync().ConfigureAwait(true)).First(static n => n.HasClass("act-period-Month"));
        await page.ClickAsync(month).ConfigureAwait(true);

        Assert.Equal("Stats_Period_Month", (await page.ByIdAsync("stats-period-now").ConfigureAwait(true)).Text.Trim());
    }

    [Fact]
    public async Task TheTableOfAgents_IsOrdered_FromTheFilters()
    {
        DomRenderer page = await this.OpenAsync().ConfigureAwait(true);

        await page.RaiseAsync(await page.ByIdAsync("stats-order").ConfigureAwait(true), "onchange", new ChangeEventArgs { Value = "Replies" }).ConfigureAwait(true);
        string[] before = await NamesAsync(page).ConfigureAwait(true);
        await page.RaiseAsync(await page.ByIdAsync("stats-direction").ConfigureAwait(true), "onchange", new ChangeEventArgs { Value = "asc" }).ConfigureAwait(true);

        Assert.Equal("Replies", (await page.ByIdAsync("stats-order").ConfigureAwait(true)).Attribute("value"));
        Assert.Equal(before.Reverse(), await NamesAsync(page).ConfigureAwait(true));
    }

    private static async Task<string[]> NamesAsync(DomRenderer page)
        => [.. (await page.NodesAsync().ConfigureAwait(false)).Where(static n => n.Tag == "th" && n.Attribute("scope") == "row")
            .Select(static n => n.Text.Trim()).Where(static n => n is "An" or "Bình")];

    private Task<DomRenderer> OpenAsync()
        => this.ShowAsync<Statistics>([AdminPermissions.ReportRead], "statistics", data =>
        {
            CareFiguresSnapshot figures = new(1, 2, 3, 4, 90_000, 7_200_000, 1, 2, 3);
            CareReportSnapshot report = new(5, 2, 1, 0, figures, [], [new(Guid.CreateVersion7(), "An", false, 1, 9, 2_000, 0), new(Guid.CreateVersion7(), "Bình", false, 7, 1, 61_000, 3)], false);
            _ = this.Session.CareReports.GetCareReportAsync(default, default, default, default, default).ReturnsForAnyArgs(Task.FromResult(new CareReportOutcome(OpStatus.Ok, report)));
            _ = this.Session.ChannelAccounts.ListChannelAccountsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new ListChannelAccountsOutcome(OpStatus.Ok, [], false)));
        });
}
