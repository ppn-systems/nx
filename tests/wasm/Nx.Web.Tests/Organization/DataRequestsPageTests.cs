// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Socket.Identity.Compliance;
using Nx.Web.Pages.Organization;
using Nx.Web.Tests.Crm;
using Xunit;

namespace Nx.Web.Tests.Organization;

/// <summary>The download of an export as the page runs it.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000", Justification = "The harness disposes every page it rendered.")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "BL0006", Justification = "DomNode of the harness.")]
public sealed class DataRequestsPageTests : CrmHarness
{
    private const string Link = "https://admin.example.com/export";

    private readonly TaskCompletionSource<(OpStatus, DataSubjectExportDownloadSnapshot?)> _answer = new();

    [Fact]
    public async Task WhileALinkIsAsked_TheButtonTakesNoSecondPress()
    {
        (DomRenderer page, Task press) = await this.PressAsync().ConfigureAwait(true);

        Assert.True((await DownloadButtonAsync(page).ConfigureAwait(true)).Has("disabled"));
        _answer.SetResult((OpStatus.Ok, new DataSubjectExportDownloadSnapshot(Link)));
        await press.ConfigureAwait(true);
        Assert.Equal([Link], this.Navigation.Visited);
        _ = await this.Session.Compliance.Received(1).GetDataSubjectExportDownloadAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task AnAnswerAfterThePageIsLeft_MovesNoBrowser()
    {
        (DomRenderer page, Task press) = await this.PressAsync().ConfigureAwait(true);

        await page.DisposeAsync().ConfigureAwait(true);
        _answer.SetResult((OpStatus.Ok, new DataSubjectExportDownloadSnapshot(Link)));
        _ = await Task.WhenAny(press, Task.Delay(TimeSpan.FromSeconds(1))).ConfigureAwait(true);

        Assert.Empty(this.Navigation.Visited);
    }

    [Fact]
    public async Task AnAnswerAfterTheSessionEnded_MovesNoBrowser()
    {
        (_, Task press) = await this.PressAsync().ConfigureAwait(true);

        await this.Admin.SignOutAsync().ConfigureAwait(true);
        _answer.SetResult((OpStatus.Ok, new DataSubjectExportDownloadSnapshot(Link)));
        _ = await Task.WhenAny(press, Task.Delay(TimeSpan.FromSeconds(1))).ConfigureAwait(true);

        Assert.DoesNotContain(Link, this.Navigation.Visited);
    }

    private static async Task<DomNode> DownloadButtonAsync(DomRenderer page)
        => Assert.Single(await page.NodesAsync().ConfigureAwait(true), static n => n.HasClass("act-download"));

    private async Task<(DomRenderer Page, Task Press)> PressAsync()
    {
        await this.SignInAsync(["*"], "data-requests").ConfigureAwait(true);
        long now = this.Time.GetUtcNow().ToUnixTimeMilliseconds();
        _ = this.Session.Compliance.ListDataSubjectRequestsAsync(default, default, default).ReturnsForAnyArgs(
            (OpStatus.Ok, (IReadOnlyList<DataSubjectRequestSnapshot>)[new(
                Guid.CreateVersion7(), DataSubjectRequestKind.Export, DataSubjectRequestStatus.Completed, Guid.CreateVersion7(), now, now, now + 60_000, 0, false)]));
        _ = this.Session.Compliance.GetDataSubjectExportDownloadAsync(default, default).ReturnsForAnyArgs(_ => _answer.Task);

        DomRenderer page = await this.RenderAsync<DataRequests>().ConfigureAwait(true);
        Task press = page.ClickAsync(await DownloadButtonAsync(page).ConfigureAwait(true));
        return (page, press);
    }
}
