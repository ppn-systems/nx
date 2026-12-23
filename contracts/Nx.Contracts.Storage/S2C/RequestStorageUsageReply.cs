// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Storage.S2C;

/// <summary>
/// Reply to <see cref="C2S.RequestStorageUsage"/>. It names no file and carries no link.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RequestStorageUsageReply : PacketBase<RequestStorageUsageReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => StorageOpCode.RequestStorageUsageReply;

    /// <summary>Operation status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Every stored byte of the organization, a file that several messages share counted once; includes pending uploads and files waiting for deletion.</summary>
    [SerializeOrder(1)]
    public long TotalBytes { get; set; }

    /// <summary>Part of the total that belongs to uploads not yet completed.</summary>
    [SerializeOrder(2)]
    public long PendingBytes { get; set; }

    /// <summary>Part of the total that waits for deletion.</summary>
    [SerializeOrder(3)]
    public long WaitingBytes { get; set; }

    /// <summary>Bytes of files sent in direct messages.</summary>
    [SerializeOrder(4)]
    public long DirectMessageBytes { get; set; }

    /// <summary>Bytes of rooms that are not listed by name: private rooms the caller is not in, and rooms past the first twenty.</summary>
    [SerializeOrder(5)]
    public long OtherRoomBytes { get; set; }

    /// <summary>Limit the organization set, or <c>0</c> for none.</summary>
    [SerializeOrder(6)]
    public long LimitBytes { get; set; }

    /// <summary>Ceiling the operator set for every organization, or <c>0</c> for none.</summary>
    [SerializeOrder(7)]
    public long CeilingBytes { get; set; }

    /// <summary>Use by purpose.</summary>
    [SerializeOrder(8)]
    public StoragePurposeUsageWire[] Purposes { get; set; } = [];

    /// <summary>Use by month of upload, the last twelve months that have any, oldest first.</summary>
    [SerializeOrder(9)]
    public StorageMonthUsageWire[] Months { get; set; } = [];

    /// <summary>The members who uploaded the most, largest first.</summary>
    [SerializeOrder(10)]
    public StorageHolderUsageWire[] Members { get; set; } = [];

    /// <summary>The rooms the caller may know that hold the most, largest first.</summary>
    [SerializeOrder(11)]
    public StorageHolderUsageWire[] Rooms { get; set; } = [];

    /// <summary>When the figures were read; the server holds them for a minute.</summary>
    [SerializeOrder(12)]
    public long AsOfUnixMs { get; set; }
}
