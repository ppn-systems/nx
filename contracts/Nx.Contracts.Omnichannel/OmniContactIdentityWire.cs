// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Omnichannel;

/// <summary>
/// A channel identity of a contact. Never carries the provider uid.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class OmniContactIdentityWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static OmniContactIdentityWire Create() => new();

    /// <summary>Channel account identifier.</summary>
    [SerializeOrder(0)]
    public Guid ChannelAccountId { get; set; }

    /// <summary>Channel kind.</summary>
    [SerializeOrder(1)]
    public ChannelKind Channel { get; set; }

    /// <summary>Display name reported by the provider.</summary>
    [SerializeOrder(2)]
    public string ProviderDisplayName { get; set; } = string.Empty;

    /// <summary>First seen time in Unix milliseconds.</summary>
    [SerializeOrder(3)]
    public long FirstSeenAtUnixMs { get; set; }

    /// <summary>Last seen time in Unix milliseconds.</summary>
    [SerializeOrder(4)]
    public long LastSeenAtUnixMs { get; set; }
}
