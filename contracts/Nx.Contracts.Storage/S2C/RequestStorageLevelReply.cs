// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Storage.S2C;

/// <summary>
/// Reply to <see cref="C2S.RequestStorageLevel"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RequestStorageLevelReply : PacketBase<RequestStorageLevelReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => StorageOpCode.RequestStorageLevelReply;

    /// <summary>Operation status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>The lower of the organization's limit and the operator's ceiling, or <c>0</c> without a limit.</summary>
    [SerializeOrder(1)]
    public long LimitBytes { get; set; }

    /// <summary>Stored bytes, unfinished uploads not included; <c>0</c> without a limit.</summary>
    [SerializeOrder(2)]
    public long UsedBytes { get; set; }
}
