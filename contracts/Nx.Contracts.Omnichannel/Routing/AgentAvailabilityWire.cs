// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Omnichannel.Routing;

/// <summary>
/// Receive status and load of one agent.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class AgentAvailabilityWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static AgentAvailabilityWire Create() => new();

    /// <summary>Agent member identifier.</summary>
    [SerializeOrder(0)]
    public Guid MemberId { get; set; }

    /// <summary>Receive status.</summary>
    [SerializeOrder(1)]
    public AgentAvailability Availability { get; set; }

    /// <summary>Whether the agent is currently online.</summary>
    [SerializeOrder(2)]
    public bool IsOnline { get; set; }

    /// <summary>Assigned conversations whose latest customer message is unanswered.</summary>
    [SerializeOrder(3)]
    public int Unreplied { get; set; }
}
