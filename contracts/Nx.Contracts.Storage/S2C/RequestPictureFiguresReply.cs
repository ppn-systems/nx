// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Storage.S2C;

/// <summary>
/// Reply to <see cref="C2S.RequestPictureFigures"/>. A file that several messages share is counted once.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RequestPictureFiguresReply : PacketBase<RequestPictureFiguresReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => StorageOpCode.RequestPictureFiguresReply;

    /// <summary>Operation status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Pictures in channels.</summary>
    [SerializeOrder(1)]
    public long ChannelCount { get; set; }

    /// <summary>Their stored bytes.</summary>
    [SerializeOrder(2)]
    public long ChannelBytes { get; set; }

    /// <summary>Pictures in 1-1 conversations.</summary>
    [SerializeOrder(3)]
    public long DirectCount { get; set; }

    /// <summary>Their stored bytes.</summary>
    [SerializeOrder(4)]
    public long DirectBytes { get; set; }

    /// <summary>The senders with the most bytes, largest first.</summary>
    [SerializeOrder(5)]
    public PictureSenderWire[] Senders { get; set; } = [];

    /// <summary>The rooms with the most bytes, largest first.</summary>
    [SerializeOrder(6)]
    public PicturePlaceWire[] Places { get; set; } = [];

    /// <summary>When the figures were read; the server holds them for a minute.</summary>
    [SerializeOrder(7)]
    public long AsOfUnixMs { get; set; }
}
