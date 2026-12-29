// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Omnichannel.Contacts;

/// <summary>
/// Another contact with the same phone number, and the newest conversation of it that the caller may see. A contact
/// with no conversation has <see cref="Guid.Empty"/> for the conversation and its account, and no channel.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class PhoneDuplicateWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static PhoneDuplicateWire Create() => new();

    /// <summary>Contact identifier.</summary>
    [SerializeOrder(0)]
    public Guid ContactId { get; set; }

    /// <summary>Shown name of the contact.</summary>
    [SerializeOrder(1)]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Conversation identifier.</summary>
    [SerializeOrder(2)]
    public Guid ConversationId { get; set; }

    /// <summary>Channel account of that conversation.</summary>
    [SerializeOrder(3)]
    public Guid ChannelAccountId { get; set; }

    /// <summary>Channel of that account.</summary>
    [SerializeOrder(4)]
    public ChannelKind ChannelKind { get; set; }
}
