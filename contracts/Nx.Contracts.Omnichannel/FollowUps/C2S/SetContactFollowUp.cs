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
/// Sets the follow-up of a customer named alone, replacing the open one. It is made in a conversation of theirs when they
/// have one. Answered with <c>SetFollowUpReply</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SetContactFollowUp : PacketBase<SetContactFollowUp>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="Note"/>; the service trims before checking the 200 characters.</summary>
    public const int MaxNote = 200 + WireBounds.TextSlack;

    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.SetContactFollowUp;

    /// <summary>Customer it is about.</summary>
    [SerializeOrder(0)]
    public Guid ContactId { get; set; }

    /// <summary>What the agent means to do.</summary>
    [SerializeOrder(1)]
    public FollowUpKind Kind { get; set; }

    /// <summary>Note, at most 200 characters; empty = none.</summary>
    [SerializeOrder(2)]
    public string Note { get; set; } = string.Empty;

    /// <summary>When it is due, in Unix milliseconds: from now to two years ahead.</summary>
    [SerializeOrder(3)]
    public long DueAtUnixMs { get; set; }

    /// <summary>Member it is for; <see cref="Guid.Empty"/> = the caller.</summary>
    [SerializeOrder(4)]
    public Guid MemberId { get; set; }

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.Note, MaxNote))
        {
            failureReason = "Note exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
