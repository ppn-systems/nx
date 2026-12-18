// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Omnichannel;

/// <summary>
/// Unified contact profile.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class OmniContactWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static OmniContactWire Create() => new();

    /// <summary>Contact identifier.</summary>
    [SerializeOrder(0)]
    public Guid ContactId { get; set; }

    /// <summary>Effective display name (agent override or provider name).</summary>
    [SerializeOrder(1)]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Display name reported by the provider.</summary>
    [SerializeOrder(2)]
    public string ProviderDisplayName { get; set; } = string.Empty;

    /// <summary>Agent-entered phone, or empty.</summary>
    [SerializeOrder(3)]
    public string Phone { get; set; } = string.Empty;

    /// <summary>Avatar storage object, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(4)]
    public Guid AvatarObjectId { get; set; }

    /// <summary>Channel identities.</summary>
    [SerializeOrder(5)]
    public OmniContactIdentityWire[] Identities { get; set; } = [];

    /// <summary>Conversations of this contact.</summary>
    [SerializeOrder(6)]
    public Guid[] ConversationIds { get; set; } = [];

    /// <summary>Last update time in Unix milliseconds.</summary>
    [SerializeOrder(7)]
    public long UpdatedAtUnixMs { get; set; }
}
