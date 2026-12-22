// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.Contacts.S2C;

/// <summary>
/// Unsolicited server push notifying a member's live devices that contacts, friend requests,
/// group invitations, or stranger-messaging privacy changed.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ContactsChangedEvent : PacketBase<ContactsChangedEvent>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.ContactsChangedEvent;

    /// <summary>Kind of contact relationship change.</summary>
    [SerializeOrder(0)]
    public ContactsChangeKind ChangeKind { get; set; }

    /// <summary>Related member, request, or invitation identifier, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(1)]
    public Guid SubjectId { get; set; }
}
