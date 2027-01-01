// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using NSubstitute;
using Nx.Web.Pages.People;
using Nx.Web.Tests.Crm;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.People;

/// <summary>The account table draws its rows in steps. Without resources a text is its key.</summary>
[SuppressMessage("Reliability", "CA2000", Justification = "The harness disposes every page it rendered.")]
public sealed class MembersRowsTests : CrmHarness
{
    [Fact]
    public async Task SelectAll_CoversTheRowsNotDrawnYet_AndShowMoreReachesThem()
    {
        DomRenderer page = await this.OpenAsync().ConfigureAwait(true);
        Assert.Equal(100, (await RowsAsync(page).ConfigureAwait(true)).Count);

        await page.RaiseAsync(await page.ByIdAsync("members-select-all").ConfigureAwait(true), "onchange", new ChangeEventArgs { Value = true }).ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("members-more").ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Equal(150, (await RowsAsync(page).ConfigureAwait(true)).Count);
        IReadOnlyList<DomNode> nodes = await page.NodesAsync().ConfigureAwait(true);

        // All but oneself and the other administrator, who cannot be selected.
        Assert.Equal(148, nodes.Count(static n => n.Tag == "input" && n.Attribute("type") == "checkbox" && n.Has("checked") && n.Attribute("id") != "members-select-all"));
        Assert.DoesNotContain(nodes, static n => n.Attribute("id") == "members-more");
    }

    [Fact]
    public async Task TheFilter_WaitsForAPauseInTyping_DrawsNoRowUntilThen_AndStartsAtTheFirstStep()
    {
        DomRenderer page = await this.OpenAsync().ConfigureAwait(true);
        await page.ClickAsync(await page.ByIdAsync("members-more").ConfigureAwait(true)).ConfigureAwait(true);
        ulong drawn = await FirstActionAsync(page).ConfigureAwait(true);

        Task first = await TypeAsync(page, "thu14").ConfigureAwait(true);
        this.Time.Advance(TimeSpan.FromMilliseconds(100));
        Task second = await TypeAsync(page, "thu").ConfigureAwait(true);
        this.Time.Advance(TimeSpan.FromMilliseconds(100));

        // A row drawn again would have a new handler.
        Assert.Equal(drawn, await FirstActionAsync(page).ConfigureAwait(true));
        Assert.Equal(150, (await RowsAsync(page).ConfigureAwait(true)).Count);

        this.Time.Advance(TimeSpan.FromMilliseconds(50));
        await Task.WhenAll(first, second).ConfigureAwait(true);

        // 148 match, drawn from the first step again.
        Assert.Equal(100, (await RowsAsync(page).ConfigureAwait(true)).Count);
    }

    [Fact]
    public async Task TheDirectory_OffersTheServersNextPage_OnceTheRowsHereAreDrawn()
    {
        DomRenderer page = await this.ShowAsync<Members>([AdminPermissions.MemberRead], "members", data =>
        {
            _ = this.Session.Members.ListMembersForAdminAsync(default).ReturnsForAnyArgs(
                Task.FromResult((Nx.Contracts.Common.OpStatus.Forbidden, (IReadOnlyList<Nx.Socket.Identity.Members.AdminMemberSnapshot>)[])));
            FakeMemberDirectory.Serve(this.Session.Members, FakeMemberDirectory.Numbered(250));
        }).ConfigureAwait(true);
        Assert.Null(await page.FindAsync(static n => n.HasClass("member-search-load-more")).ConfigureAwait(true));

        await page.ClickAsync(await page.ByIdAsync("members-more").ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Equal(200, (await RowsAsync(page).ConfigureAwait(true)).Count);
        Assert.NotNull(await page.FindAsync(static n => n.HasClass("member-search-load-more")).ConfigureAwait(true));
    }

    private static async Task<IReadOnlyList<DomNode>> RowsAsync(DomRenderer page)
        => [.. (await page.NodesAsync().ConfigureAwait(true)).Where(static n => n.HasClass("member-name"))];

    private static async Task<ulong> FirstActionAsync(DomRenderer page)
        => (await page.FindAsync(static n => n.HasClass("act-edit")).ConfigureAwait(true))!.Handlers["onclick"];

    // The task of the event ends with the pause, which only the test's clock ends: the caller awaits it afterwards.
    private static async Task<Task> TypeAsync(DomRenderer page, string text)
    {
        DomNode box = await page.ByIdAsync("members-filter").ConfigureAwait(true);
        return page.RaiseAsync(box, "oninput", new ChangeEventArgs { Value = text });
    }

    // 150 accounts: oneself, another administrator and 148 members.
    private Task<DomRenderer> OpenAsync()
    {
        FakeMembers accounts = new();
        _ = accounts.Add("Toi", "toi@example.com", id: Me, roles: ["admin"]);
        for (int i = 0; i < 148; i++)
        {
            string number = i.ToString("000", CultureInfo.InvariantCulture);
            _ = accounts.Add("Nguoi " + number, "thu" + number + "@example.com");
        }

        return this.ShowAsync<Members>(
            [AdminPermissions.MemberRead, AdminPermissions.MemberUpdate, AdminPermissions.MemberDisable, AdminPermissions.RoleRead, "chat.message.post"], "members", data =>
            {
                _ = this.Session.Members.ListMembersForAdminAsync(default).ReturnsForAnyArgs(
                    _ => accounts.Client.Members.ListMembersForAdminAsync(CancellationToken.None));
                _ = this.Session.Roles.ListOrganizationRolesAsync(default).ReturnsForAnyArgs(
                    _ => accounts.Client.Roles.ListOrganizationRolesAsync(CancellationToken.None));
            });
    }
}
