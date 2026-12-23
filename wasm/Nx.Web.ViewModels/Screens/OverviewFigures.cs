// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Globalization;

namespace Nx.Web.ViewModels.Screens;

/// <summary>A figure of the overview. <see cref="IsAtLeast"/> marks a count that stopped at a page limit.</summary>
public readonly record struct OverviewCount(int Value, bool IsAtLeast = false)
{
    /// <summary>Gets the figure as shown: <c>100+</c> when more rows exist than were counted.</summary>
    public string Text => this.Value.ToString(CultureInfo.InvariantCulture) + (this.IsAtLeast ? "+" : string.Empty);
}

/// <summary>Member figures. <see cref="NotYetIn"/> counts enabled members who never signed in or must still change their password.</summary>
public sealed record MemberFigures(
    OverviewCount Active,
    OverviewCount Invited,
    OverviewCount Disabled,
    OverviewCount NotYetIn,
    OverviewCount ActiveSessions);

/// <summary>
/// Data-subject request figures over the newest page. <see cref="Open"/> is queued or running, and
/// <see cref="Overdue"/> the open ones past their deadline.
/// </summary>
public sealed record RequestFigures(OverviewCount Open, OverviewCount Failed, OverviewCount Blocked, OverviewCount Overdue);

/// <summary>Channel accounts by state.</summary>
public sealed record ChannelFigures(int Active, int Connecting, int Degraded, int NeedsRelogin, int Disabled);

/// <summary>Failed sign-ins and lockouts of the last seven days, and the lockouts of the last 24 hours.</summary>
public sealed record SignInFigures(OverviewCount FailedSevenDays, OverviewCount LockoutsSevenDays, OverviewCount LockoutsLastDay);

/// <summary>The latest administrative actions, newest first.</summary>
public sealed record AdminActivity(IReadOnlyList<AuditRow> Rows);

/// <summary>What the line at the top of the overview says.</summary>
public enum OverviewVerdict
{
    /// <summary>The member may see none of the sources the verdict is built from.</summary>
    None,

    /// <summary>Nothing found yet and a source is still loading.</summary>
    Checking,

    /// <summary>At least one thing needs attention.</summary>
    Attention,

    /// <summary>Nothing found, but a source could not be loaded.</summary>
    Incomplete,

    /// <summary>Every source the member may see loaded and none needs attention.</summary>
    InOrder,
}

/// <summary>One thing that needs attention: the text (<c>{0}</c> is the count) and the page that handles it.</summary>
public sealed record OverviewAttention(string TextKey, OverviewCount Count, string Href);
