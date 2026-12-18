// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.C2S;

/// <summary>
/// Lists conversation tags.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListOmniTags : PacketBase<ListOmniTags>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ListOmniTags;

    /// <summary>Include archived tags.</summary>
    [SerializeOrder(0)]
    public bool IncludeArchived { get; set; }
}
