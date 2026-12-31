// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Storage.S2C;

/// <summary>
/// Reply to <see cref="C2S.RequestLibraryFigures"/>. A file that several rows share is counted once.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RequestLibraryFiguresReply : PacketBase<RequestLibraryFiguresReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => StorageOpCode.RequestLibraryFiguresReply;

    /// <summary>Operation status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Files and bytes by kind of place and of file.</summary>
    [SerializeOrder(1)]
    public LibraryTotalWire[] Totals { get; set; } = [];

    /// <summary>The senders with the most bytes, largest first.</summary>
    [SerializeOrder(2)]
    public LibrarySenderWire[] Senders { get; set; } = [];

    /// <summary>The rooms and conversations with the most bytes, largest first.</summary>
    [SerializeOrder(3)]
    public LibraryPlaceWire[] Places { get; set; } = [];

    /// <summary>When the figures were read; the server holds them for a minute.</summary>
    [SerializeOrder(4)]
    public long AsOfUnixMs { get; set; }
}
