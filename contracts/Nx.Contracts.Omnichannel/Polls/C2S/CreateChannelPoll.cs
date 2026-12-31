// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Omnichannel.Polls.C2S;

/// <summary>Creates a poll in a group of a channel. Sent once, on one press.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class CreateChannelPoll : PacketBase<CreateChannelPoll>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="Question"/>: the service limit plus <c>WireBounds.TextSlack</c> (the service trims before checking).</summary>
    public const int MaxQuestion = 300 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="Options"/>.</summary>
    public const int MaxOptions = 10;

    /// <summary>Wire-level maximum length of one option.</summary>
    public const int MaxOptionsItemLength = 120 + WireBounds.TextSlack;

    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.CreateChannelPoll;

    /// <summary>Client-generated id of this request; the same id never asks twice.</summary>
    [SerializeOrder(0)]
    public Guid ClientRequestId { get; set; }

    /// <summary>Group conversation.</summary>
    [SerializeOrder(1)]
    public Guid ConversationId { get; set; }

    /// <summary>The question.</summary>
    [SerializeOrder(2)]
    public string Question { get; set; } = string.Empty;

    /// <summary>The options, 2 to 10.</summary>
    [SerializeOrder(3)]
    public string[] Options { get; set; } = [];

    /// <summary>Whether several options can be chosen.</summary>
    [SerializeOrder(4)]
    public bool Multiple { get; set; }

    /// <summary>Whether the provider hides who voted.</summary>
    [SerializeOrder(5)]
    public bool Anonymous { get; set; }

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.Question, MaxQuestion))
        {
            failureReason = "Question exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.WithinItems(this.Options, MaxOptions, MaxOptionsItemLength))
        {
            failureReason = "Options exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
