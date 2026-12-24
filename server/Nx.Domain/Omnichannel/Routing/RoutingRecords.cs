// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Omnichannel.Routing;

namespace Nx.Domain.Omnichannel.Routing;

/// <summary>Working hours of one weekday (<c>0</c> Sunday .. <c>6</c> Saturday); minutes are of the local day, end may be lower than start for overnight shifts.</summary>
/// <param name="DayOfWeek">Day of week, 0 Sunday through 6 Saturday.</param>
/// <param name="StartMinute">Start minute of day, 0..1440.</param>
/// <param name="EndMinute">End minute of day, 0..1440.</param>
public readonly record struct WorkingDay(byte DayOfWeek, short StartMinute, short EndMinute);

/// <summary>Routing configuration of one channel account (a missing row means <see cref="CreateDefault"/>).</summary>
public sealed record RoutingSettings
{
    /// <summary>Gets the owning channel account.</summary>
    public required Guid ChannelAccountId { get; init; }

    /// <summary>Gets the distribution mode.</summary>
    public RoutingMode Mode { get; init; } = RoutingMode.Manual;

    /// <summary>Gets the presence policy.</summary>
    public OnlinePolicy OnlinePolicy { get; init; } = OnlinePolicy.PreferOnline;

    /// <summary>Gets the conversation visibility.</summary>
    public VisibilityMode Visibility { get; init; } = VisibilityMode.All;

    /// <summary>Gets a value indicating whether the agent order is shuffled at the start of each cycle.</summary>
    public bool ShuffleEachCycle { get; init; }

    /// <summary>Gets a value indicating whether the first agent who replies to an unassigned conversation is assigned (self-claim mode).</summary>
    public bool AutoAssignFirstReplier { get; init; } = true;

    /// <summary>Gets the maximum unanswered conversations per agent; <c>0</c> is unlimited.</summary>
    public int MaxUnrepliedPerAgent { get; init; }

    /// <summary>Gets a value indicating whether returning customers stay with their previous agent.</summary>
    public bool KeepReturningCustomerAgent { get; init; } = true;

    /// <summary>Gets the minutes unread before escalation; <c>0</c> disables escalation.</summary>
    public int EscalateUnreadAfterMinutes { get; init; }

    /// <summary>Gets the maximum extra agents added by escalation.</summary>
    public int EscalationMaxExtraAgents { get; init; } = 1;

    /// <summary>Gets a value indicating whether working hours apply.</summary>
    public bool UseWorkingHours { get; init; }

    /// <summary>Gets the UTC offset of the working hours in minutes.</summary>
    public short UtcOffsetMinutes { get; init; } = 420;

    /// <summary>Gets the working hours per weekday.</summary>
    public IReadOnlyList<WorkingDay> WorkingDays { get; init; } = [];

    /// <summary>Gets the behaviour outside working hours.</summary>
    public OffHoursPolicy OffHoursPolicy { get; init; } = OffHoursPolicy.Queue;

    /// <summary>Gets the optimistic version (incremented on every write).</summary>
    public int Version { get; init; } = 1;

    /// <summary>Creates the defaults used when no row exists.</summary>
    public static RoutingSettings CreateDefault(Guid channelAccountId) => new() { ChannelAccountId = channelAccountId, Version = 0 };
}

/// <summary>One member of an inbox routing pool.</summary>
/// <param name="MemberId">Agent member.</param>
/// <param name="Weight">Round-robin weight, 1..100.</param>
/// <param name="SortOrder">Display and cycle order.</param>
/// <param name="LastAssignedAt">UTC time of the latest automatic assignment.</param>
public readonly record struct RoutingAgent(Guid MemberId, int Weight, int SortOrder, DateTimeOffset? LastAssignedAt = null);

/// <summary>Receive status of one member.</summary>
/// <param name="MemberId">Agent member.</param>
/// <param name="Availability">Receive status.</param>
public readonly record struct AgentStatus(Guid MemberId, AgentAvailability Availability);

/// <summary>Per-agent workload counters.</summary>
/// <param name="MemberId">Agent member.</param>
/// <param name="Unreplied">Conversations assigned to the member whose latest customer message has not been answered (<c>waiting_since</c> set).</param>
public readonly record struct AgentLoad(Guid MemberId, int Unreplied);

/// <summary>One slot of the persisted weighted cycle.</summary>
/// <param name="MemberId">Agent member.</param>
/// <param name="Position">Order inside the cycle (lowest first).</param>
/// <param name="Remaining">Assignments left for the member in this cycle.</param>
public readonly record struct CycleSlot(Guid MemberId, int Position, int Remaining);

/// <summary>Strategy and eligibility inputs of one automatic assignment attempt.</summary>
public sealed record AutoAssignRequest
{
    /// <summary>Gets the strategy (round-robin or load-balanced).</summary>
    public required RoutingMode Mode { get; init; }

    /// <summary>Gets the eligible members, already filtered by availability, presence and working hours, in preference order.</summary>
    public required IReadOnlyList<Guid> Candidates { get; init; }

    /// <summary>Gets the per-agent unreplied cap re-checked inside the transaction; <c>0</c> is unlimited.</summary>
    public int MaxUnrepliedPerAgent { get; init; }

    /// <summary>Gets a value indicating whether the cycle is shuffled when it is refilled.</summary>
    public bool ShuffleEachCycle { get; init; }

    /// <summary>Gets the previous agent of a returning customer; when set, the cap is ignored.</summary>
    public Guid? StickyMemberId { get; init; }

    /// <summary>
    /// Gets the member whose own action assigns, who is not told about it; <see langword="null"/> when the system
    /// distributes or escalates.
    /// </summary>
    public Guid? ActingMemberId { get; init; }
}

/// <summary>Outcome of an automatic assignment attempt.</summary>
/// <param name="AssignedMemberId">The chosen member, or <see langword="null"/> when nobody was assigned.</param>
public readonly record struct AutoAssignResult(Guid? AssignedMemberId);

/// <summary>An unassigned open conversation waiting for distribution.</summary>
/// <param name="ConversationId">Conversation.</param>
/// <param name="ChannelAccountId">Owning channel account.</param>
/// <param name="WaitingSince">UTC time the oldest unanswered inbound arrived.</param>
public readonly record struct QueuedConversation(Guid ConversationId, Guid ChannelAccountId, DateTimeOffset? WaitingSince);

/// <summary>An assigned conversation that nobody read in time.</summary>
/// <param name="ConversationId">Conversation.</param>
/// <param name="ChannelAccountId">Owning channel account.</param>
/// <param name="EscalationCount">Extra agents already added.</param>
/// <param name="AssigneeMemberIds">Assignees at read time; the write re-checks them under the conversation lock.</param>
public readonly record struct EscalationCandidate(Guid ConversationId, Guid ChannelAccountId, int EscalationCount, IReadOnlyList<Guid> AssigneeMemberIds);

/// <summary>Who may see a conversation at publish time (used for per-connection realtime filtering).</summary>
/// <param name="Visibility">Inbox visibility mode.</param>
/// <param name="AssigneeMemberIds">Current assignees.</param>
public sealed record Audience(VisibilityMode Visibility, IReadOnlyList<Guid> AssigneeMemberIds)
{
    /// <summary>Gets an audience that includes every reader.</summary>
    public static Audience Everyone { get; } = new(VisibilityMode.All, []);
}
