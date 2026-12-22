// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.Domain.Omnichannel.Routing;

/// <summary>
/// Pure validation rules of the routing-settings admin command: allowed ranges for mode, presence policy,
/// escalation, UTC offset, working-day windows, pool size and agent weight. Performs no I/O.
/// </summary>
public static class RoutingSettingsRules
{
    /// <summary>Maximum agents in one routing pool.</summary>
    public const int MaxAgents = 200;

    /// <summary>Maximum working-day windows (seven days with up to four windows each); a default the owner may change.</summary>
    public const int MaxWorkingDays = 28;

    /// <summary>Maximum agent weight.</summary>
    public const int MaxWeight = 100;

    /// <summary>Maximum value of <see cref="RoutingSettings.MaxUnrepliedPerAgent"/>.</summary>
    public const int MaxUnrepliedPerAgentLimit = 10_000;

    /// <summary>Maximum minutes unread before escalation (seven days).</summary>
    public const int MaxEscalationMinutes = 7 * 24 * 60;

    /// <summary>Maximum extra agents added by escalation.</summary>
    public const int MaxEscalationAgents = 10;

    /// <summary>Minimum UTC offset in minutes.</summary>
    public const int MinUtcOffsetMinutes = -720;

    /// <summary>Maximum UTC offset in minutes.</summary>
    public const int MaxUtcOffsetMinutes = 840;

    /// <summary>Maximum minute of day (inclusive, end of day).</summary>
    public const int MaxMinuteOfDay = 1440;

    /// <summary>Maximum day of week (0 Sunday through 6 Saturday).</summary>
    public const int MaxDayOfWeek = 6;

    /// <summary>Determines whether the settings and agent pool satisfy every admin rule.</summary>
    /// <param name="settings">Routing settings to validate.</param>
    /// <param name="agents">Routing pool to validate.</param>
    /// <returns><see langword="true"/> when the combination may be saved.</returns>
    public static bool IsValid(RoutingSettings settings, IReadOnlyList<RoutingAgent> agents)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(agents);

        if (settings.ChannelAccountId == Guid.Empty
            || !Enum.IsDefined(settings.Mode)
            || !Enum.IsDefined(settings.OnlinePolicy)
            || !Enum.IsDefined(settings.Visibility)
            || !Enum.IsDefined(settings.OffHoursPolicy)
            || settings.MaxUnrepliedPerAgent is < 0 or > MaxUnrepliedPerAgentLimit
            || settings.EscalateUnreadAfterMinutes is < 0 or > MaxEscalationMinutes
            || settings.EscalationMaxExtraAgents is < 0 or > MaxEscalationAgents
            || settings.UtcOffsetMinutes is < MinUtcOffsetMinutes or > MaxUtcOffsetMinutes
            || settings.WorkingDays.Count > MaxWorkingDays
            || agents.Count > MaxAgents)
        {
            return false;
        }

        for (int i = 0; i < settings.WorkingDays.Count; i++)
        {
            WorkingDay day = settings.WorkingDays[i];
            if (day.DayOfWeek > MaxDayOfWeek
                || day.StartMinute is < 0 or > MaxMinuteOfDay
                || day.EndMinute is < 0 or > MaxMinuteOfDay)
            {
                return false;
            }
        }

        HashSet<Guid> seen = [];
        for (int i = 0; i < agents.Count; i++)
        {
            RoutingAgent agent = agents[i];
            if (agent.MemberId == Guid.Empty || agent.Weight is < 1 or > MaxWeight || !seen.Add(agent.MemberId))
            {
                return false;
            }
        }

        return true;
    }
}
