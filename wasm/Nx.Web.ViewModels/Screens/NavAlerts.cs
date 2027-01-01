// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Globalization;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// What is late or broken and waits for the signed-in member, for the whole portal. The red numbers of the menu and the
/// one button of the bar are both read from here, so they cannot disagree.
/// </summary>
/// <param name="Channels">Channel accounts that need attention; 0 for a member who cannot act on them.</param>
/// <param name="Reminders">Staff matters that are over and this member can act on.</param>
public sealed record NavAlerts(int Channels, int Reminders)
{
    /// <summary>The largest number written out in full.</summary>
    private const int Most = 99;

    /// <summary>Gets the number of the button: everything its list names.</summary>
    public int Total => this.Channels + this.Reminders;

    /// <summary>Returns the red number of the page <paramref name="href"/>; 0 when it has none.</summary>
    public int Of(string href) => href switch
    {
        "channels" => this.Channels,
        "staff-reminders" => this.Reminders,
        _ => 0,
    };

    /// <summary>Returns the red number of <paramref name="area"/>: the sum of its pages'.</summary>
    public int Of(NavArea area)
    {
        System.ArgumentNullException.ThrowIfNull(area);
        int sum = 0;
        foreach (NavItem page in area.Pages)
        {
            sum += this.Of(page.Href);
        }

        return sum;
    }

    /// <summary>Returns <paramref name="number"/> as a badge writes it: "99+" above 99.</summary>
    public static string Text(int number)
        => number > Most ? Most.ToString(CultureInfo.InvariantCulture) + "+" : number.ToString(CultureInfo.CurrentCulture);
}
