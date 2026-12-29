// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Contracts.Omnichannel.FollowUps;

namespace Nx.Contracts.Omnichannel.Customers;

/// <summary>
/// One customer in care: a contact with an open deal, an open follow-up, or both.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class CustomerWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static CustomerWire Create() => new();

    /// <summary>Contact identifier.</summary>
    [SerializeOrder(0)]
    public Guid ContactId { get; set; }

    /// <summary>Name of the contact as the inbox shows it.</summary>
    [SerializeOrder(1)]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>The conversation to open; <see cref="Guid.Empty"/> = none the caller sees.</summary>
    [SerializeOrder(2)]
    public Guid ConversationId { get; set; }

    /// <summary>Channel of that conversation; <c>0</c> without one.</summary>
    [SerializeOrder(3)]
    public ChannelKind ChannelKind { get; set; }

    /// <summary>Members assigned to that conversation.</summary>
    [SerializeOrder(4)]
    public Guid[] AssigneeMemberIds { get; set; } = [];

    /// <summary>When its last message was sent, in Unix milliseconds; <c>0</c> = never.</summary>
    [SerializeOrder(5)]
    public long LastMessageAtUnixMs { get; set; }

    /// <summary>The open deal; an empty id when there is none.</summary>
    [SerializeOrder(6)]
    public DealWire Deal { get; set; } = new();

    /// <summary>The open follow-up; an empty id when there is none.</summary>
    [SerializeOrder(7)]
    public FollowUpWire FollowUp { get; set; } = new();
}
