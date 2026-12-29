// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Omnichannel.FollowUps;

/// <summary>
/// The next task of an agent about a customer, as open or finished.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class FollowUpWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static FollowUpWire Create() => new();

    /// <summary>Follow-up identifier; <see cref="Guid.Empty"/> = no follow-up.</summary>
    [SerializeOrder(0)]
    public Guid FollowUpId { get; set; }

    /// <summary>Contact the follow-up belongs to.</summary>
    [SerializeOrder(1)]
    public Guid ContactId { get; set; }

    /// <summary>Conversation the follow-up was made in; <see cref="Guid.Empty"/> for a customer without one.</summary>
    [SerializeOrder(2)]
    public Guid ConversationId { get; set; }

    /// <summary>What the agent means to do.</summary>
    [SerializeOrder(3)]
    public FollowUpKind Kind { get; set; }

    /// <summary>The agent's note; empty when there is none.</summary>
    [SerializeOrder(4)]
    public string Note { get; set; } = string.Empty;

    /// <summary>When it is due, in Unix milliseconds.</summary>
    [SerializeOrder(5)]
    public long DueAtUnixMs { get; set; }

    /// <summary>Member it is for.</summary>
    [SerializeOrder(6)]
    public Guid MemberId { get; set; }

    /// <summary>Member who made it.</summary>
    [SerializeOrder(7)]
    public Guid CreatedByMemberId { get; set; }

    /// <summary>When it was made, in Unix milliseconds.</summary>
    [SerializeOrder(8)]
    public long CreatedAtUnixMs { get; set; }

    /// <summary>Version to send back with a finish or a cancel.</summary>
    [SerializeOrder(9)]
    public int Version { get; set; }

    /// <summary>When it was finished, in Unix milliseconds; <c>0</c> = open.</summary>
    [SerializeOrder(10)]
    public long DoneAtUnixMs { get; set; }

    /// <summary>Member who finished it; <see cref="Guid.Empty"/> = open.</summary>
    [SerializeOrder(11)]
    public Guid DoneByMemberId { get; set; }
}
