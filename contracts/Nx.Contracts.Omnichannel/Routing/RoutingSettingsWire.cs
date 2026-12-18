// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Omnichannel;

/// <summary>
/// Routing and distribution settings of one channel account. A value of <c>0</c> means off / unlimited for numeric limits.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RoutingSettingsWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static RoutingSettingsWire Create() => new();

    /// <summary>Channel account identifier.</summary>
    [SerializeOrder(0)]
    public Guid ChannelAccountId { get; set; }

    /// <summary>Distribution mode.</summary>
    [SerializeOrder(1)]
    public RoutingMode Mode { get; set; }

    /// <summary>Presence policy.</summary>
    [SerializeOrder(2)]
    public OnlinePolicy OnlinePolicy { get; set; }

    /// <summary>Conversation visibility.</summary>
    [SerializeOrder(3)]
    public VisibilityMode Visibility { get; set; }

    /// <summary>Shuffle agent order every cycle.</summary>
    [SerializeOrder(4)]
    public bool ShuffleEachCycle { get; set; }

    /// <summary>Assign to the first agent who replies.</summary>
    [SerializeOrder(5)]
    public bool AutoAssignFirstReplier { get; set; }

    /// <summary>Maximum unanswered conversations per agent; <c>0</c> unlimited.</summary>
    [SerializeOrder(6)]
    public int MaxUnrepliedPerAgent { get; set; }

    /// <summary>Returning customers stay with their previous agent.</summary>
    [SerializeOrder(7)]
    public bool KeepReturningCustomerAgent { get; set; }

    /// <summary>Minutes unread before escalating; <c>0</c> off.</summary>
    [SerializeOrder(8)]
    public int EscalateUnreadAfterMinutes { get; set; }

    /// <summary>Maximum extra agents added by escalation.</summary>
    [SerializeOrder(9)]
    public int EscalationMaxExtraAgents { get; set; }

    /// <summary>Whether working hours apply.</summary>
    [SerializeOrder(10)]
    public bool UseWorkingHours { get; set; }

    /// <summary>UTC offset of working hours in minutes.</summary>
    [SerializeOrder(11)]
    public short UtcOffsetMinutes { get; set; }

    /// <summary>Working hours per weekday.</summary>
    [SerializeOrder(12)]
    public WorkingDayWire[] WorkingDays { get; set; } = [];

    /// <summary>Behaviour outside working hours.</summary>
    [SerializeOrder(13)]
    public OffHoursPolicy OffHoursPolicy { get; set; }

    /// <summary>Routing pool.</summary>
    [SerializeOrder(14)]
    public RoutingAgentWire[] Agents { get; set; } = [];
}
