// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Identity.Sessions;

/// <summary>
/// Packable wire form of one active device session (no token material).
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class DeviceSessionWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static DeviceSessionWire Create() => new();

    /// <summary>Device session identifier.</summary>
    [SerializeOrder(0)]
    public Guid DeviceSessionId { get; set; }

    /// <summary>Human-readable device label.</summary>
    [SerializeOrder(1)]
    public string DeviceName { get; set; } = string.Empty;

    /// <summary>Creation time as Unix milliseconds (UTC).</summary>
    [SerializeOrder(2)]
    public long CreatedAtUnixMs { get; set; }

    /// <summary>Last activity as Unix milliseconds (UTC).</summary>
    [SerializeOrder(3)]
    public long LastSeenAtUnixMs { get; set; }

    /// <summary>True when this is the caller's current device session.</summary>
    [SerializeOrder(4)]
    public bool IsCurrent { get; set; }
}
