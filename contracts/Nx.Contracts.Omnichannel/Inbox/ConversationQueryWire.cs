// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Omnichannel;

/// <summary>
/// Filter criteria for querying conversations.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ConversationQueryWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static ConversationQueryWire Create() => new();

    /// <summary>Channel accounts to include; empty for all.</summary>
    [SerializeOrder(0)]
    public Guid[] ChannelAccountIds { get; set; } = [];

    /// <summary>States to include; empty for all.</summary>
    [SerializeOrder(1)]
    public ConversationState[] States { get; set; } = [];

    /// <summary>Assignee criterion.</summary>
    [SerializeOrder(2)]
    public AssigneeFilter Assignee { get; set; }

    /// <summary>Member for <c>AssigneeFilter.Member</c>.</summary>
    [SerializeOrder(3)]
    public Guid AssigneeMemberId { get; set; }

    /// <summary>Tags to match.</summary>
    [SerializeOrder(4)]
    public Guid[] TagIds { get; set; } = [];

    /// <summary>Require all tags instead of any.</summary>
    [SerializeOrder(5)]
    public bool TagMatchAll { get; set; }

    /// <summary>Only conversations unread by the caller.</summary>
    [SerializeOrder(6)]
    public bool UnreadOnly { get; set; }

    /// <summary>Reply-state criterion.</summary>
    [SerializeOrder(7)]
    public ReplyFilter Reply { get; set; }

    /// <summary>Phone criterion.</summary>
    [SerializeOrder(8)]
    public PhoneFilter Phone { get; set; }

    /// <summary>Lower time bound, or <c>0</c>.</summary>
    [SerializeOrder(9)]
    public long FromUnixMs { get; set; }

    /// <summary>Upper time bound, or <c>0</c>.</summary>
    [SerializeOrder(10)]
    public long ToUnixMs { get; set; }

    /// <summary>Free-text search, or empty.</summary>
    [SerializeOrder(11)]
    public string Text { get; set; } = string.Empty;

    /// <summary>Sort order.</summary>
    [SerializeOrder(12)]
    public ConversationSort Sort { get; set; }
}
