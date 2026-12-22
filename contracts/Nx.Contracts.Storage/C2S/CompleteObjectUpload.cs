// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Storage.C2S;

/// <summary>
/// Marks a pending object upload as completed after the client finishes uploading bytes via the presigned URL.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class CompleteObjectUpload : PacketBase<CompleteObjectUpload>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => StorageOpCode.CompleteObjectUpload;

    /// <summary>Server-generated object identifier.</summary>
    [SerializeOrder(0)]
    public Guid ObjectId { get; set; }
}
