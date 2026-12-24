// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Chat.Polls.C2S;

/// <summary>
/// Creates a poll as a user message whose body is the question, using <see cref="ClientMessageId"/> for idempotency.
/// </summary>
[Packet]
[PacketIdempotent]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class CreatePoll : PacketBase<CreatePoll>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="Question"/>; must equal <c>PollPolicy.MaxQuestionLength</c> plus <c>WireBounds.TextSlack</c> (the service trims before checking).</summary>
    public const int MaxQuestion = 300 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="Options"/>; must equal <c>PollPolicy.MaxOptions</c>.</summary>
    public const int MaxOptions = 10;

    /// <summary>Wire-level maximum length of one option; must equal <c>PollPolicy.MaxOptionLength</c> plus <c>WireBounds.TextSlack</c>.</summary>
    public const int MaxOptionsItemLength = 120 + WireBounds.TextSlack;

    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.CreatePoll;

    /// <summary>Target room identifier.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Client-generated UUIDv7 idempotency key reused across retries.</summary>
    [SerializeOrder(1)]
    public Guid ClientMessageId { get; set; }

    /// <summary>The question.</summary>
    [SerializeOrder(2)]
    public string Question { get; set; } = string.Empty;

    /// <summary>The options, 2 to 10.</summary>
    [SerializeOrder(3)]
    public string[] Options { get; set; } = [];

    /// <summary>Whether a member may pick more than one option.</summary>
    [SerializeOrder(4)]
    public bool Multiple { get; set; }

    /// <summary>Whether nobody can see who voted. Chosen at creation and never changes.</summary>
    [SerializeOrder(5)]
    public bool Anonymous { get; set; }

    /// <summary>End time in UTC Unix milliseconds, or <c>0</c> without one.</summary>
    [SerializeOrder(6)]
    public long ClosesAtUnixMs { get; set; }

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
