// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Storage.S2C;

/// <summary>
/// Server reply containing a short-lived download ticket and object metadata.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RequestObjectDownloadTicketReply : PacketBase<RequestObjectDownloadTicketReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => StorageOpCode.RequestObjectDownloadTicketReply;

    /// <summary>Operation status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>HTTP base URL of the sidecar presign endpoint.</summary>
    [SerializeOrder(1)]
    public string SidecarBaseUrl { get; set; } = string.Empty;

    /// <summary>HMAC-signed short-lived download ticket exchanged with the sidecar.</summary>
    [SerializeOrder(2)]
    public string PresignTicket { get; set; } = string.Empty;
}
