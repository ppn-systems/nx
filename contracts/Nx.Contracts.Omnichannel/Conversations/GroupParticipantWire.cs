// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Omnichannel.Conversations;

/// <summary>
/// Wire summary of one person who has written in a group conversation.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class GroupParticipantWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static GroupParticipantWire Create() => new();

    /// <summary>Provider user identifier of the participant.</summary>
    [SerializeOrder(0)]
    public string ProviderUserId { get; set; } = string.Empty;

    /// <summary>Latest display name of the participant.</summary>
    [SerializeOrder(1)]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Time of the participant's latest message, Unix milliseconds.</summary>
    [SerializeOrder(2)]
    public long LastMessageAtUnixMs { get; set; }
}
