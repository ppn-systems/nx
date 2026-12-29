// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Omnichannel.FollowUps.C2S;

/// <summary>
/// Marks a follow-up done and, in the same transaction, can set the next one of the customer.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class FinishFollowUp : PacketBase<FinishFollowUp>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="NextNote"/>; the service trims before checking the 200 characters.</summary>
    public const int MaxNextNote = 200 + WireBounds.TextSlack;

    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.FinishFollowUp;

    /// <summary>Follow-up to finish.</summary>
    [SerializeOrder(0)]
    public Guid FollowUpId { get; set; }

    /// <summary>Version the caller read.</summary>
    [SerializeOrder(1)]
    public int Version { get; set; }

    /// <summary>Kind of the next one; ignored without a next one.</summary>
    [SerializeOrder(2)]
    public FollowUpKind NextKind { get; set; }

    /// <summary>Note of the next one; empty = none.</summary>
    [SerializeOrder(3)]
    public string NextNote { get; set; } = string.Empty;

    /// <summary>When the next one is due, in Unix milliseconds; <c>0</c> = no next one.</summary>
    [SerializeOrder(4)]
    public long NextDueAtUnixMs { get; set; }

    /// <summary>Member the next one is for; <see cref="Guid.Empty"/> = the caller.</summary>
    [SerializeOrder(5)]
    public Guid NextMemberId { get; set; }

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.NextNote, MaxNextNote))
        {
            failureReason = "NextNote exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
