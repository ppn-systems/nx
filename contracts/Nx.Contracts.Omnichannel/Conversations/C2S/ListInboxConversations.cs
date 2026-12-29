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
/// Reads one page of the conversations the caller may see that pass every filter set: newest message first, with
/// <see cref="NotAnswered"/> the longest waiting first. The next page starts at the <c>NextConversationId</c> and
/// <c>NextPosition</c> of the reply before, sent with the same filters. A conversation that gets a message or is answered
/// between two pages moves: it can be missed or come a second time. The caller keeps one row per conversation id and
/// learns of a moved one from the conversation pushes, or reads the first page again.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListInboxConversations : PacketBase<ListInboxConversations>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Most tags a request may name.</summary>
    public const int MaxTagIds = 10;

    /// <summary>Most channel accounts a request may name.</summary>
    public const int MaxChannelAccountIds = 20;

    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ListInboxConversations;

    /// <summary>Only single customers who wrote last and wait for a reply.</summary>
    [SerializeOrder(0)]
    public bool NotAnswered { get; set; }

    /// <summary>Only conversations unread for the caller, or marked unread by hand.</summary>
    [SerializeOrder(1)]
    public bool Unread { get; set; }

    /// <summary>With or without a phone number. Either choice is about people: it returns no group conversation.</summary>
    [SerializeOrder(2)]
    public InboxPhoneFilter Phone { get; set; }

    /// <summary>Only conversations assigned to this member; <see cref="Guid.Empty"/> = any.</summary>
    [SerializeOrder(3)]
    public Guid AssigneeMemberId { get; set; }

    /// <summary>Only conversations assigned to nobody; not together with <see cref="AssigneeMemberId"/>.</summary>
    [SerializeOrder(4)]
    public bool Unassigned { get; set; }

    /// <summary>Only conversations with any of these tags; empty = any.</summary>
    [SerializeOrder(5)]
    public Guid[] TagIds { get; set; } = [];

    /// <summary>Only conversations of these channel accounts; empty = all.</summary>
    [SerializeOrder(6)]
    public Guid[] ChannelAccountIds { get; set; } = [];

    /// <summary>Last message at or after this instant, in Unix milliseconds; <c>0</c> = no bound.</summary>
    [SerializeOrder(7)]
    public long LastMessageFromUnixMs { get; set; }

    /// <summary>
    /// Last message before this instant, which is itself left out, in Unix milliseconds; <c>0</c> = no bound. For whole days
    /// send the local midnight after the last one. It must be later than <see cref="LastMessageFromUnixMs"/>.
    /// </summary>
    [SerializeOrder(8)]
    public long LastMessageToUnixMs { get; set; }

    /// <summary>Only conversations whose contact has an open deal on this step; <see cref="Guid.Empty"/> = any.</summary>
    [SerializeOrder(9)]
    public Guid StageId { get; set; }

    /// <summary><c>NextConversationId</c> of the page before; <see cref="Guid.Empty"/> = the first page.</summary>
    [SerializeOrder(10)]
    public Guid AfterConversationId { get; set; }

    /// <summary><c>NextPosition</c> of the page before, unchanged.</summary>
    [SerializeOrder(11)]
    public long AfterPosition { get; set; }

    /// <summary>Most rows wanted; at most 50 are returned, and <c>0</c> means 50.</summary>
    [SerializeOrder(12)]
    public int Limit { get; set; }

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.TagIds, MaxTagIds) || !WireBounds.Within(this.ChannelAccountIds, MaxChannelAccountIds))
        {
            failureReason = "A filter list exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
