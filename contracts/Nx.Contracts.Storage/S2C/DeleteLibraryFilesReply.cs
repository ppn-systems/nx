// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Storage.S2C;

/// <summary>
/// Reply to <see cref="C2S.DeleteLibraryFiles"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class DeleteLibraryFilesReply : PacketBase<DeleteLibraryFilesReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => StorageOpCode.DeleteLibraryFilesReply;

    /// <summary>Operation status; rate limited when the hour's limit stopped the request.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>One answer for each file asked for.</summary>
    [SerializeOrder(1)]
    public LibraryDeletionWire[] Items { get; set; } = [];

    /// <summary>Forwarded copies that were deleted.</summary>
    [SerializeOrder(2)]
    public int CopiesDeleted { get; set; }

    /// <summary>Bytes that will be freed: files whose last row is gone.</summary>
    [SerializeOrder(3)]
    public long FreedBytes { get; set; }

    /// <summary>Some of the deleted files are still kept elsewhere.</summary>
    [SerializeOrder(4)]
    public bool KeptElsewhere { get; set; }
}
