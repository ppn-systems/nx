// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using Nx.Web.ViewModels.Screens.AuditLog;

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
    OverviewCount NotYetIn);

/// <summary>
/// Data-subject request figures. An open request is queued or running: <see cref="Overdue"/> counts those past their
/// deadline, <see cref="Pending"/> those still within it, and <see cref="OlderNotChecked"/> says that older requests exist
/// beyond the pages read.
/// </summary>
public sealed record RequestFigures(
    OverviewCount Failed,
    OverviewCount Blocked,
    OverviewCount Overdue,
    bool OlderNotChecked,
    OverviewCount Pending = default);

/// <summary>
/// Channel accounts by state. <see cref="Active"/> leaves out the accounts that no connector serves, and
/// <see cref="DegradedForShort"/> counts the degraded accounts that do not yet need attention.
/// </summary>
public sealed record ChannelFigures(int Active, int Connecting, int NeedsRelogin, int Disabled, int DegradedForShort = 0);

/// <summary>
/// The customers of this moment: who waits for a reply, open conversations without anybody in charge, open conversations,
/// the longest present wait (null when nobody waits), and when this was read.
/// </summary>
public sealed record CareNow(int Waiting, int Unassigned, int Open, TimeSpan? LongestWait, DateTimeOffset ReadAt);

/// <summary>The sign-in lockouts of the last 24 hours.</summary>
public sealed record SignInFigures(OverviewCount LockoutsLastDay);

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

    /// <summary>Nothing needs attention, but there is no channel account yet, so nobody can write in.</summary>
    NoChannel,
}

/// <summary>One thing that needs attention: the text (<c>{0}</c> is the count) and the page that handles it.</summary>
public sealed record OverviewAttention(string TextKey, OverviewCount Count, string Href, bool IsBroken = false);
