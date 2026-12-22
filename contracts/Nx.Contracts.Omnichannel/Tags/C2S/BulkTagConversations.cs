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
/// Adds and removes tags on many conversations.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class BulkTagConversations : PacketBase<BulkTagConversations>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="ConversationIds"/>; must equal <c>TagService.MaxBulkConversations</c>.</summary>
    public const int MaxConversationIds = 100;

    /// <summary>Wire-level bound for <see cref="AddTagIds"/>; must equal <c>TagService.MaxBulkTags</c>.</summary>
    public const int MaxAddTagIds = 10;

    /// <summary>Wire-level bound for <see cref="RemoveTagIds"/>; must equal <c>TagService.MaxBulkTags</c>.</summary>
    public const int MaxRemoveTagIds = 10;

    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.BulkTagConversations;

    /// <summary>Target conversations.</summary>
    [SerializeOrder(0)]
    public Guid[] ConversationIds { get; set; } = [];

    /// <summary>Tags to add.</summary>
    [SerializeOrder(1)]
    public Guid[] AddTagIds { get; set; } = [];

    /// <summary>Tags to remove.</summary>
    [SerializeOrder(2)]
    public Guid[] RemoveTagIds { get; set; } = [];

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.ConversationIds, MaxConversationIds))
        {
            failureReason = "ConversationIds exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.AddTagIds, MaxAddTagIds))
        {
            failureReason = "AddTagIds exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.RemoveTagIds, MaxRemoveTagIds))
        {
            failureReason = "RemoveTagIds exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
