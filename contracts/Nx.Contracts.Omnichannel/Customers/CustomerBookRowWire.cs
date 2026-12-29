// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Omnichannel.Customers;

/// <summary>
/// One customer of the book. It holds no full phone number and no amount of money.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class CustomerBookRowWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static CustomerBookRowWire Create() => new();

    /// <summary>Contact identifier.</summary>
    [SerializeOrder(0)]
    public Guid ContactId { get; set; }

    /// <summary>Name of the contact as the inbox shows it.</summary>
    [SerializeOrder(1)]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>The phone with only its last three digits shown; empty without a phone. The full number is read with <c>GetContact</c>.</summary>
    [SerializeOrder(2)]
    public string MaskedPhone { get; set; } = string.Empty;

    /// <summary>Channels of the conversations the caller may see.</summary>
    [SerializeOrder(3)]
    public ChannelKind[] ChannelKinds { get; set; } = [];

    /// <summary>Step of the open deal; <see cref="Guid.Empty"/> without one.</summary>
    [SerializeOrder(4)]
    public Guid StageId { get; set; }

    /// <summary>Tags of the conversations the caller may see.</summary>
    [SerializeOrder(5)]
    public Guid[] TagIds { get; set; } = [];

    /// <summary>Members in charge of the conversations the caller may see.</summary>
    [SerializeOrder(6)]
    public Guid[] AssigneeMemberIds { get; set; } = [];

    /// <summary>How many deals were won.</summary>
    [SerializeOrder(7)]
    public int TimesBought { get; set; }

    /// <summary>When the last deal was won, in Unix milliseconds; <c>0</c> = never.</summary>
    [SerializeOrder(8)]
    public long LastPurchaseAtUnixMs { get; set; }

    /// <summary>When the newest message of any conversation of the customer was sent; <c>0</c> = never.</summary>
    [SerializeOrder(9)]
    public long LastMessageAtUnixMs { get; set; }

    /// <summary>When the customer was added, in Unix milliseconds.</summary>
    [SerializeOrder(10)]
    public long AddedAtUnixMs { get; set; }

    /// <summary>The conversation to open; <see cref="Guid.Empty"/> = none the caller sees.</summary>
    [SerializeOrder(11)]
    public Guid ConversationId { get; set; }
}
