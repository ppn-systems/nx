// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Storage.C2S;

/// <summary>
/// Requests a short-lived download ticket for an authorized object in the caller's organization.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RequestObjectDownloadTicket : PacketBase<RequestObjectDownloadTicket>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => StorageOpCode.RequestObjectDownloadTicket;

    /// <summary>Target object identifier.</summary>
    [SerializeOrder(0)]
    public Guid ObjectId { get; set; }
}
