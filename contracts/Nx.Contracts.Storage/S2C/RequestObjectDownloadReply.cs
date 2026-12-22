// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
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
public sealed partial class RequestObjectDownloadReply : PacketBase<RequestObjectDownloadReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => StorageOpCode.RequestObjectDownloadReply;

    /// <summary>Operation status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Object identifier.</summary>
    [SerializeOrder(1)]
    public Guid ObjectId { get; set; }

    /// <summary>HTTP base URL of the sidecar presign endpoint.</summary>
    [SerializeOrder(2)]
    public string SidecarBaseUrl { get; set; } = string.Empty;

    /// <summary>HMAC-signed short-lived download ticket exchanged with the sidecar.</summary>
    [SerializeOrder(3)]
    public string PresignTicket { get; set; } = string.Empty;

    /// <summary>Original client file name.</summary>
    [SerializeOrder(4)]
    public string OriginalFileName { get; set; } = string.Empty;

    /// <summary>Declared MIME content type.</summary>
    [SerializeOrder(5)]
    public string ContentType { get; set; } = string.Empty;

    /// <summary>Object size in bytes.</summary>
    [SerializeOrder(6)]
    public long SizeBytes { get; set; }

    /// <summary>Ticket expiration timestamp in UTC Unix milliseconds.</summary>
    [SerializeOrder(7)]
    public long ExpiresAtUnixMs { get; set; }
}
