// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.StaffRecords.C2S;

/// <summary>Asks for a link to save a file; audited each time and never repeated by a client.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class DownloadStaffFile : PacketBase<DownloadStaffFile>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.DownloadStaffFile;

    /// <summary>File id.</summary>
    [SerializeOrder(0)]
    public Guid FileId { get; set; }
}
