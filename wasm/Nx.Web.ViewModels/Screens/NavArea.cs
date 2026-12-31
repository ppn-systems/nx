// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// One area of the portal shell: a group of pages shown as one entry of the top bar (the tab bar on a phone).
/// The member's own devices belong to no area; they are reached from the account menu.
/// </summary>
public sealed record NavArea(string Key, string LabelKey, IReadOnlyList<NavItem> Pages)
{
    private static readonly (string Key, string LabelKey, string[] Hrefs)[] s_areas =
    [
        ("overview", "Nav_Overview", ["overview"]),
        ("crm", "Nav_Area_Crm", ["customers", "tasks", "statistics", "deal-stages"]),
        ("people", "Nav_Area_People", ["members", "staff-reminders", "roles", "units"]),
        ("channels", "Nav_Area_Channels", ["channels", "availability", "tags", "quick-replies", "proxies"]),
        ("organization", "Nav_Area_Organization", ["settings", "announcements", "rooms", "storage", "files"]),
        ("oversight", "Nav_Area_Oversight", ["audit", "data-requests"]),
    ];

    /// <summary>Where the area opens: its first page the member may see.</summary>
    public string Href => this.Pages[0].Href;

    /// <summary>Returns the areas holding at least one page the signed-in member may see, areas and pages in display order.</summary>
    public static NavArea[] For(Func<string, bool> can)
    {
        NavItem[] items = NavItem.For(can);
        return
        [
            .. s_areas
                .Select(area => new NavArea(area.Key, area.LabelKey, [.. area.Hrefs.SelectMany(href => items.Where(item => string.Equals(item.Href, href, StringComparison.Ordinal)))]))
                .Where(static area => area.Pages.Count > 0),
        ];
    }

    /// <summary>Returns the area of the page at <paramref name="relativePath"/> (base-relative), or null.</summary>
    public static NavArea? Current(IReadOnlyList<NavArea> areas, string relativePath)
    {
        ArgumentNullException.ThrowIfNull(areas);
        ArgumentNullException.ThrowIfNull(relativePath);
        string[] segments = relativePath.Split('?', '#')[0].Split('/', StringSplitOptions.RemoveEmptyEntries);
        // "members/{id}/sessions" is a member's page; the bare "sessions" is on no area's list.
        return segments.Length == 0 ? null : Find(areas, segments[0]);
    }

    private static NavArea? Find(IReadOnlyList<NavArea> areas, string href)
        => areas.FirstOrDefault(area => area.Pages.Any(page => string.Equals(page.Href, href, StringComparison.Ordinal)));
}
