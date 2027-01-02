// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Socket.Identity.Organizations;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Announcements;
using Nx.Web.Pages.Organization;
using Nx.Web.Tests.Crm;
using Xunit;

namespace Nx.Web.Tests.Organization;

/// <summary>The announcements page as it is drawn.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000", Justification = "The harness disposes every page it rendered.")]
public sealed class AnnouncementsPageTests : CrmHarness
{
    [Fact]
    public async Task AnAnnouncementThatRuns_SaysHowManyConfirmedIt_InWords_NotInMarkup()
    {
        await this.SignInAsync(["*"], "announcements").ConfigureAwait(true);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        _ = this.Session.Announcements.ListAnnouncementsAsync(default, default).ReturnsForAnyArgs(
            (OpStatus.Ok, (IReadOnlyList<ManagedAnnouncementSnapshot>)[new(Guid.CreateVersion7(), "T", "B", AnnouncementLevel.Important, now, now.AddDays(1), AnnouncementState.Active, "A", false, 0, now)], false));

        DomRenderer page = await this.RenderAsync<Announcements>().ConfigureAwait(true);

        IReadOnlyList<DomNode> nodes = await page.NodesAsync().ConfigureAwait(true);
        Assert.Contains(nodes, static n => n.HasClass("announcement-count") && n.Text.Contains("Announcements_Confirmed", StringComparison.Ordinal));
        Assert.DoesNotContain(nodes, static n => n.Text.Contains("<span", StringComparison.Ordinal));
    }
}
