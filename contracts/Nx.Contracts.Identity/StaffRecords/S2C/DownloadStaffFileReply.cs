// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Identity.StaffRecords.S2C;

/// <summary>Reply to <see cref="C2S.DownloadStaffFile"/>. The link is a credential.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class DownloadStaffFileReply : PacketBase<DownloadStaffFileReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.DownloadStaffFileReply;

    /// <summary>Outcome.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Signed URL of the store, read with a GET.</summary>
    [SerializeOrder(1)]
    public string Url { get; set; } = string.Empty;
}
