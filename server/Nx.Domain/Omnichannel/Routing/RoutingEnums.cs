// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Domain.Omnichannel.Routing;

/// <summary>Distribution mode of an inbox (numeric values match the wire enum).</summary>
public enum RoutingMode : byte
{
    /// <summary>No automatic assignment.</summary>
    Manual = 1,

    /// <summary>Agents claim unassigned conversations themselves.</summary>
    SelfClaim = 2,

    /// <summary>Weighted round-robin distribution.</summary>
    RoundRobin = 3,

    /// <summary>Fewest open conversations first.</summary>
    LoadBalanced = 4,
}

/// <summary>Presence policy for automatic distribution.</summary>
public enum OnlinePolicy : byte
{
    /// <summary>Presence is ignored.</summary>
    IgnoreOnline = 1,

    /// <summary>Only online agents receive conversations.</summary>
    OnlineOnly = 2,

    /// <summary>Online agents first, offline agents as fallback.</summary>
    PreferOnline = 3,
}

/// <summary>Inbox visibility for members without the assign permission.</summary>
public enum VisibilityMode : byte
{
    /// <summary>Every conversation of the inbox.</summary>
    All = 1,

    /// <summary>Own and unassigned conversations.</summary>
    AssignedAndUnassigned = 2,

    /// <summary>Own conversations only.</summary>
    AssignedOnly = 3,
}

/// <summary>Behaviour outside working hours.</summary>
public enum OffHoursPolicy : byte
{
    /// <summary>Distribute as usual.</summary>
    AssignAnyway = 1,

    /// <summary>Distribute only to online agents.</summary>
    OnlineOnly = 2,

    /// <summary>Leave unassigned until working hours resume.</summary>
    Queue = 3,
}

/// <summary>Receive status of an agent.</summary>
public enum AgentAvailability : byte
{
    /// <summary>Receives new conversations.</summary>
    Available = 1,

    /// <summary>Temporarily skipped.</summary>
    Away = 2,

    /// <summary>Never receives automatic assignments; admin-only.</summary>
    Locked = 3,
}
