// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Socket.Omnichannel.Accounts;
using Nx.Web.Layout;
using Nx.Web.Tests.Crm;
using Nx.Web.Tests.Omnichannel;
using Nx.Web.Tests.StaffRecords;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.Layout;

/// <summary>The frame of every page: the menu, the line of pages and the one button for what waits.</summary>
[SuppressMessage("Reliability", "CA2000", Justification = "The harness disposes every page it rendered.")]
public sealed class FrameTests : CrmHarness
{
    private static readonly string[] s_both = [AdminPermissions.ChannelAccountManage, AdminPermissions.StaffRecordRead, AdminPermissions.StaffRecordManage];

    [Theory]
    [InlineData("members", 2, 1)]
    [InlineData("channels", 0, 3)]
    [InlineData("staff-reminders", 3, 0)]
    public async Task TheNumberOfTheButton_IsWhatItsListNames_AndWhatTheMenuCounts(string path, int channels, int reminders)
    {
        DomRenderer page = await this.OpenAsync(s_both, path, channels, reminders).ConfigureAwait(true);
        IReadOnlyList<DomNode> nodes = await page.NodesAsync().ConfigureAwait(true);

        string expected = (channels + reminders).ToString(CultureInfo.InvariantCulture);
        Assert.Equal(expected, (await page.ByIdAsync("alerts-count").ConfigureAwait(true)).Text);
        // The change is said by the region alone; a role on the number too would say it twice.
        Assert.Null((await page.ByIdAsync("alerts-count").ConfigureAwait(true)).Attribute("role"));
        Assert.Equal("status", (await page.ByIdAsync("alerts-live").ConfigureAwait(true)).Attribute("role"));
        Assert.Equal("Nav_Alerts_Announce", (await page.ByIdAsync("alerts-live").ConfigureAwait(true)).Text);
        Assert.Equal(channels > 0, nodes.Any(static n => n.Attribute("id") == "relogin-notice"));
        Assert.Equal(reminders > 0, nodes.Any(static n => n.Attribute("id") == "reminder-notice"));

        // The menu and the line of pages are both drawn; each adds up to the button.
        int menu = nodes.Where(static n => n.HasClass("area")).SelectMany(static n => n.All()).Where(static n => n.HasClass("nav__badge"))
            .Sum(static n => int.Parse(n.Text, CultureInfo.InvariantCulture));
        Assert.Equal(channels + reminders, menu);
        DomNode strip = nodes.Single(static n => n.HasClass("strip"));
        int own = path == "channels" ? channels : reminders;
        Assert.Equal(own, strip.All().Where(static n => n.HasClass("nav__badge")).Sum(static n => int.Parse(n.Text, CultureInfo.InvariantCulture)));
    }

    [Theory]
    [InlineData("overview", 2)]
    [InlineData("members", 0)]
    public async Task TheButton_IsNotDrawnOnTheOverview_NorWithNothingWaiting(string path, int channels)
    {
        DomRenderer page = await this.OpenAsync([.. s_both, AdminPermissions.MemberRead], path, channels, 0).ConfigureAwait(true);

        Assert.Null(await page.FindAsync(static n => n.Attribute("id") == "alerts-button").ConfigureAwait(true));
        // The region stays where the button is left out, so coming back says nothing anew.
        Assert.Equal(channels > 0 ? "Nav_Alerts_Announce" : string.Empty, (await page.ByIdAsync("alerts-live").ConfigureAwait(true)).Text);
    }

    [Theory]
    [InlineData(99, "99")]
    [InlineData(100, "99+")]
    public void ANumberAbove99_IsCutShort(int number, string text) => Assert.Equal(text, NavAlerts.Text(number));

    [Fact]
    public async Task AMemberWithOneArea_HasNoMenu_AndTheLineOfPagesNamesEveryPage()
    {
        DomRenderer page = await this.OpenAsync(Reader, "customers", 0, 0).ConfigureAwait(true);
        IReadOnlyList<DomNode> nodes = await page.NodesAsync().ConfigureAwait(true);

        Assert.DoesNotContain(nodes, static n => n.HasClass("areas") || n.HasClass("area-pages"));
        Assert.Equal(
            ["customers", "tasks"],
            nodes.Single(static n => n.HasClass("strip")).All().Where(static n => n.Tag == "a").Select(static n => n.Attribute("href")));
    }

    [Fact]
    public async Task TheOpenAreaOfTheMenu_ShowsItsPages_AndMarksTheOneOnScreen()
    {
        DomRenderer page = await this.OpenAsync(s_both, "staff-reminders", 1, 0).ConfigureAwait(true);
        IReadOnlyList<DomNode> nodes = await page.NodesAsync().ConfigureAwait(true);

        DomNode pages = nodes.Single(static n => n.HasClass("area-pages"));
        Assert.Equal(["members", "staff-reminders"], pages.All().Where(static n => n.Tag == "a").Select(static n => n.Attribute("href")));
        Assert.Equal("page", pages.All().Single(static n => n.Attribute("href") == "staff-reminders").Attribute("aria-current"));
        Assert.Null(pages.All().Single(static n => n.Attribute("href") == "members").Attribute("aria-current"));
    }

    private async Task<DomRenderer> OpenAsync(string[] permissions, string path, int channels, int reminders)
    {
        await this.SignInAsync(permissions, path).ConfigureAwait(true);
        ChannelAccountSnapshot[] rows = [.. Enumerable.Range(0, channels).Select(static i => ChannelTestSupport.Account("Trang " + i, ChannelAccountState.NeedsRelogin))];
        _ = this.Session.ChannelAccounts.ListChannelAccountsAsync(Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(new ListChannelAccountsOutcome(OpStatus.Ok, rows, true)));
        FakeStaffRecords staff = new(this.Session.StaffRecords);
        for (int i = 0; i < reminders; i++)
        {
            staff.Remind(Guid.CreateVersion7(), "An " + i, StaffReminderKind.Contract, 20261201);
        }

        return await this.RenderAsync<MainLayout>().ConfigureAwait(true);
    }
}
