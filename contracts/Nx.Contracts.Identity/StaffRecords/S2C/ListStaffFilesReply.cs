// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Identity.StaffRecords.S2C;

/// <summary>Reply to <see cref="C2S.ListStaffFiles"/>.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListStaffFilesReply : PacketBase<ListStaffFilesReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.ListStaffFilesReply;

    /// <summary>Outcome.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Whether the file store is said to encrypt; without it no file can be added.</summary>
    [SerializeOrder(1)]
    public bool StoreEncrypts { get; set; }

    /// <summary>The files, newest first.</summary>
    [SerializeOrder(2)]
    public StaffFileWire[] Files { get; set; } = [];
}
