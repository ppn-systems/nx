// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Storage.C2S;

/// <summary>
/// Sets or removes the storage limit of the caller's organization.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SetStorageLimit : PacketBase<SetStorageLimit>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => StorageOpCode.SetStorageLimit;

    /// <summary>Limit in bytes, or <c>0</c> for none. A negative number, or one above the operator's ceiling, is invalid.</summary>
    [SerializeOrder(0)]
    public long LimitBytes { get; set; }
}
