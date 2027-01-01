// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Omnichannel.Conversations.C2S;

/// <summary>
/// Replaces conversation assignees. Replies with <c>MutationResult</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SetConversationAssignees : PacketBase<SetConversationAssignees>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="AssigneeMemberIds"/>; must equal <c>ConversationAssignmentService.MaxAssignees</c>.</summary>
    public const int MaxAssigneeMemberIds = 20;

    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.SetConversationAssignees;

    /// <summary>Conversation identifier.</summary>
    [SerializeOrder(0)]
    public Guid ConversationId { get; set; }

    /// <summary>Assigned member identifiers.</summary>
    [SerializeOrder(1)]
    public Guid[] AssigneeMemberIds { get; set; } = [];

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.AssigneeMemberIds, MaxAssigneeMemberIds))
        {
            failureReason = "AssigneeMemberIds exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
