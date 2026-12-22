// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Serialization;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Omnichannel.Messages;

/// <summary>
/// Wire description of one outbound @mention: the provider user addressed and the span of the message body that names them.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ChannelMentionWire
{
    /// <summary>Most mentions one message may carry.</summary>
    public const int MaxPerMessage = 20;

    /// <summary>Wire-level bound for <see cref="ProviderUserId"/>.</summary>
    public const int MaxProviderUserId = 64;

    /// <summary>Longest provider user identifier accepted in a mention.</summary>
    public const int MaxProviderUserIdLength = MaxProviderUserId;

    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static ChannelMentionWire Create() => new();

    /// <summary>Provider user identifier of the person addressed.</summary>
    [SerializeOrder(0)]
    public string ProviderUserId { get; set; } = string.Empty;

    /// <summary>Zero-based UTF-16 index in the message body where the mention starts.</summary>
    [SerializeOrder(1)]
    public int Offset { get; set; }

    /// <summary>Length of the mention span in UTF-16 chars.</summary>
    [SerializeOrder(2)]
    public int Length { get; set; }

    /// <summary>Returns <see langword="true"/> when every string field is within its wire bound.</summary>
    /// <returns>Whether the DTO is within bounds.</returns>
    public bool IsWithinBounds() => WireBounds.Within(this.ProviderUserId, MaxProviderUserId);
}
