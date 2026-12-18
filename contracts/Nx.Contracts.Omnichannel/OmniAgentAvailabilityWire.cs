// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Omnichannel;

/// <summary>
/// Receive status and load of one agent.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class OmniAgentAvailabilityWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static OmniAgentAvailabilityWire Create() => new();

    /// <summary>Agent member identifier.</summary>
    [SerializeOrder(0)]
    public Guid MemberId { get; set; }

    /// <summary>Receive status.</summary>
    [SerializeOrder(1)]
    public OmniAgentAvailability Availability { get; set; }

    /// <summary>Whether the agent is currently online.</summary>
    [SerializeOrder(2)]
    public bool IsOnline { get; set; }

    /// <summary>Open assigned conversation count.</summary>
    [SerializeOrder(3)]
    public int OpenAssigned { get; set; }

    /// <summary>Unanswered conversation count.</summary>
    [SerializeOrder(4)]
    public int Unreplied { get; set; }
}
