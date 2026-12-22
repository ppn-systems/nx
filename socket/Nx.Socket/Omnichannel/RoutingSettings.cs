// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Routing;

namespace Nx.Socket.Omnichannel;

/// <summary>One member of a routing pool.</summary>
public sealed record RoutingAgentSnapshot(Guid MemberId, int Weight, int SortOrder);

/// <summary>One working-hours window of a routing configuration.</summary>
public sealed record WorkingDaySnapshot(byte DayOfWeek, short StartMinute, short EndMinute);

/// <summary>Immutable copy of the routing settings of one channel account.</summary>
public sealed record RoutingSettingsSnapshot
{
    /// <summary>Gets the channel account the settings belong to.</summary>
    public Guid ChannelAccountId { get; init; }

    /// <summary>Gets the assignment mode.</summary>
    public RoutingMode Mode { get; init; }

    /// <summary>Gets the policy applied to agents that are offline.</summary>
    public OnlinePolicy OnlinePolicy { get; init; }

    /// <summary>Gets the conversation visibility mode.</summary>
    public VisibilityMode Visibility { get; init; }

    /// <summary>Gets a value indicating whether the pool is shuffled each cycle.</summary>
    public bool ShuffleEachCycle { get; init; }

    /// <summary>Gets a value indicating whether the first replier is auto-assigned.</summary>
    public bool AutoAssignFirstReplier { get; init; }

    /// <summary>Gets the maximum unreplied conversations per agent (0 = unlimited).</summary>
    public int MaxUnrepliedPerAgent { get; init; }

    /// <summary>Gets a value indicating whether a returning customer keeps their previous agent.</summary>
    public bool KeepReturningCustomerAgent { get; init; }

    /// <summary>Gets the minutes after which unread conversations escalate.</summary>
    public int EscalateUnreadAfterMinutes { get; init; }

    /// <summary>Gets the maximum extra agents added by escalation.</summary>
    public int EscalationMaxExtraAgents { get; init; }

    /// <summary>Gets a value indicating whether working hours apply.</summary>
    public bool UseWorkingHours { get; init; }

    /// <summary>Gets the UTC offset of the working-hours clock, in minutes.</summary>
    public short UtcOffsetMinutes { get; init; }

    /// <summary>Gets the working-hours windows.</summary>
    public IReadOnlyList<WorkingDaySnapshot> WorkingDays { get; init; } = [];

    /// <summary>Gets the policy outside working hours.</summary>
    public OffHoursPolicy OffHoursPolicy { get; init; }

    /// <summary>Gets the routing pool.</summary>
    public IReadOnlyList<RoutingAgentSnapshot> Agents { get; init; } = [];
}

/// <summary>Client outcome of <c>GetRoutingSettings</c>.</summary>
public sealed record GetRoutingSettingsOutcome(OpStatus Status, RoutingSettingsSnapshot Settings)
{
    /// <summary>Gets a value indicating whether the call succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}
