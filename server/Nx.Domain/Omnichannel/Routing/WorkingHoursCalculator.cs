// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.Domain.Omnichannel.Routing;

/// <summary>Pure working-hours evaluation in a fixed UTC offset.</summary>
public static class WorkingHoursCalculator
{
    private const int MinutesPerDay = 1440;

    /// <summary>
    /// Returns whether <paramref name="utcNow"/> falls within any of <paramref name="days"/> at
    /// <paramref name="offsetMinutes"/> from UTC. A range whose end is lower than its start is an overnight shift
    /// that continues on the next weekday. An empty schedule means "always within".
    /// </summary>
    public static bool IsWithin(DateTimeOffset utcNow, short offsetMinutes, IReadOnlyList<WorkingDay> days)
    {
        ArgumentNullException.ThrowIfNull(days);
        if (days.Count == 0)
        {
            return true;
        }

        DateTimeOffset local = utcNow.ToUniversalTime().AddMinutes(offsetMinutes);
        int today = (int)local.DayOfWeek;
        int minute = (local.Hour * 60) + local.Minute;

        for (int i = 0; i < days.Count; i++)
        {
            WorkingDay day = days[i];
            if (day.StartMinute == day.EndMinute)
            {
                continue;
            }

            if (day.StartMinute < day.EndMinute)
            {
                if (day.DayOfWeek == today && minute >= day.StartMinute && minute < day.EndMinute)
                {
                    return true;
                }

                continue;
            }

            // Overnight: [start, 24:00) on the day itself and [00:00, end) on the following day.
            if (day.DayOfWeek == today && minute >= day.StartMinute && minute < MinutesPerDay)
            {
                return true;
            }

            if (((day.DayOfWeek + 1) % 7) == today && minute < day.EndMinute)
            {
                return true;
            }
        }

        return false;
    }
}
