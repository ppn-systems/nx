// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Storage.C2S;

/// <summary>
/// Requests the figures of the file library.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RequestLibraryFigures : PacketBase<RequestLibraryFigures>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => StorageOpCode.RequestLibraryFigures;
}
