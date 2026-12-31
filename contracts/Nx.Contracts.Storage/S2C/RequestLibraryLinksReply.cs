// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Storage.S2C;

/// <summary>
/// Reply to <see cref="C2S.RequestLibraryLinks"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RequestLibraryLinksReply : PacketBase<RequestLibraryLinksReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => StorageOpCode.RequestLibraryLinksReply;

    /// <summary>Operation status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>One answer for each file asked for.</summary>
    [SerializeOrder(1)]
    public LibraryLinkWire[] Links { get; set; } = [];
}
