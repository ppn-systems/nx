// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.C2S;

/// <summary>
/// Creates or updates a tag.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class UpsertOmniTag : PacketBase<UpsertOmniTag>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.UpsertOmniTag;

    /// <summary>Tag to update; <see cref="Guid.Empty"/> creates.</summary>
    [SerializeOrder(0)]
    public Guid TagId { get; set; }

    /// <summary>Tag name.</summary>
    [SerializeOrder(1)]
    public string Name { get; set; } = string.Empty;

    /// <summary>ARGB color.</summary>
    [SerializeOrder(2)]
    public uint ColorArgb { get; set; }
}
