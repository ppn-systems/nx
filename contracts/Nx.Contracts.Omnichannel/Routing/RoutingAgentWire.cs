// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Omnichannel.Routing;

/// <summary>
/// One agent in a channel account routing pool.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RoutingAgentWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static RoutingAgentWire Create() => new();

    /// <summary>Agent member identifier.</summary>
    [SerializeOrder(0)]
    public Guid MemberId { get; set; }

    /// <summary>Round-robin weight; <c>0</c> uses the default.</summary>
    [SerializeOrder(1)]
    public int Weight { get; set; }

    /// <summary>Display order.</summary>
    [SerializeOrder(2)]
    public int SortOrder { get; set; }
}
