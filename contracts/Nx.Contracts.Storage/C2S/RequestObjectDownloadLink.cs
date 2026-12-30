// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Storage.C2S;

/// <summary>
/// Requests a finished download link to the object store. Only the purposes the server lists for links are accepted.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RequestObjectDownloadLink : PacketBase<RequestObjectDownloadLink>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => StorageOpCode.RequestObjectDownloadLink;

    /// <summary>Target object identifier.</summary>
    [SerializeOrder(0)]
    public Guid ObjectId { get; set; }
}
