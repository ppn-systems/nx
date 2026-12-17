// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.C2S;

/// <summary>
/// Creates a public or private channel inside the caller's organization.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class CreateChannel : PacketBase<CreateChannel>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.CreateChannel;

    /// <summary>Channel kind (<see cref="RoomKindWire.PublicChannel"/> or <see cref="RoomKindWire.PrivateChannel"/>).</summary>
    [SerializeOrder(0)]
    public RoomKindWire Kind { get; set; } = RoomKindWire.PublicChannel;

    /// <summary>Channel display name.</summary>
    [SerializeOrder(1)]
    public string Name { get; set; } = string.Empty;

    /// <summary>Optional channel topic.</summary>
    [SerializeOrder(2)]
    public string Topic { get; set; } = string.Empty;

    /// <summary>Initial posting policy for the channel.</summary>
    [SerializeOrder(3)]
    public RoomPostPolicyWire PostPolicy { get; set; }

    /// <summary>Initial member identifiers to add alongside the creator.</summary>
    [SerializeOrder(4)]
    public Guid[] InitialMemberIds { get; set; } = [];
}
