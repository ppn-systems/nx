// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Contacts.S2C;

/// <summary>
/// Unsolicited server push reporting a changed contact.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ContactChangedEvent : PacketBase<ContactChangedEvent>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ContactChangedEvent;

    /// <summary>Updated contact.</summary>
    [SerializeOrder(0)]
    public ContactWire Contact { get; set; } = new();
}
