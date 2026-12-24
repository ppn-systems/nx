// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Globalization;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// A figure of the overview. <see cref="IsAtLeast"/> marks a count that stopped at a page limit; when nothing was
/// counted below the limit the figure is unknown and shown as a dash.
/// </summary>
public readonly record struct OverviewCount(int Value, bool IsAtLeast = false)
{
    /// <summary>Gets the figure as shown: <c>100+</c> when more rows exist than were counted.</summary>
    public string Text => !this.IsAtLeast
        ? this.Value.ToString(CultureInfo.InvariantCulture)
        : this.Value == 0 ? "—" : this.Value.ToString(CultureInfo.InvariantCulture) + "+";
}

/// <summary>Member figures. <see cref="NotYetIn"/> counts enabled members who never signed in or must still change their password.</summary>
public sealed record MemberFigures(
    OverviewCount Active,
    OverviewCount Invited,
    OverviewCount Disabled,
    OverviewCount NotYetIn,
    OverviewCount ActiveSessions);

/// <summary>
/// Data-subject request figures. <see cref="Open"/> is queued or running, <see cref="Overdue"/> the open ones past
/// their deadline, and <see cref="OlderNotChecked"/> says that older requests exist beyond the pages read.
/// </summary>
public sealed record RequestFigures(OverviewCount Open, OverviewCount Failed, OverviewCount Blocked, OverviewCount Overdue, bool OlderNotChecked);

/// <summary>
/// Channel accounts by state. <see cref="Unserved"/> counts the active accounts that no connector serves; they are not in
/// <see cref="Active"/>.
/// </summary>
public sealed record ChannelFigures(int Active, int Connecting, int Degraded, int NeedsRelogin, int Disabled, int Unserved = 0);

/// <summary>Failed sign-ins and lockouts of the last seven days, and the lockouts of the last 24 hours.</summary>
public sealed record SignInFigures(OverviewCount FailedSevenDays, OverviewCount LockoutsSevenDays, OverviewCount LockoutsLastDay);

/// <summary>
/// The latest administrative actions, newest first. <see cref="OlderNotRead"/> says that the list is short because
/// only the newest log entries were read.
/// </summary>
public sealed record AdminActivity(IReadOnlyList<AuditRow> Rows, bool OlderNotRead);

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
