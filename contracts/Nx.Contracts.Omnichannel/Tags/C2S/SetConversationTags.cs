// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Omnichannel.Tags.C2S;

/// <summary>
/// Replaces the tags of a conversation. Replies with <c>MutationResult</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SetConversationTags : PacketBase<SetConversationTags>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="TagIds"/>; must equal <c>TagService.MaxTagsPerConversation</c>.</summary>
    public const int MaxTagIds = 50;

    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.SetConversationTags;

    /// <summary>Conversation identifier.</summary>
    [SerializeOrder(0)]
    public Guid ConversationId { get; set; }

    /// <summary>New tag set.</summary>
    [SerializeOrder(1)]
    public Guid[] TagIds { get; set; } = [];

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.TagIds, MaxTagIds))
        {
            failureReason = "TagIds exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
