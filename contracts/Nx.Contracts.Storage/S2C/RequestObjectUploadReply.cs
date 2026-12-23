// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Storage.S2C;

/// <summary>
/// Server reply containing the allocated object identifier and signed upload ticket for <c>Nx.Sidecar</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RequestObjectUploadReply : PacketBase<RequestObjectUploadReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => StorageOpCode.RequestObjectUploadReply;

    /// <summary>Operation status. <see cref="OpStatus.Conflict"/> means the organization's storage limit is reached.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Server-generated object identifier (UUIDv7).</summary>
    [SerializeOrder(1)]
    public Guid ObjectId { get; set; }

    /// <summary>HTTP base URL of the sidecar presign endpoint.</summary>
    [SerializeOrder(2)]
    public string SidecarBaseUrl { get; set; } = string.Empty;

    /// <summary>HMAC-signed short-lived upload ticket exchanged with the sidecar.</summary>
    [SerializeOrder(3)]
    public string PresignTicket { get; set; } = string.Empty;

    /// <summary>Ticket expiration timestamp in UTC Unix milliseconds.</summary>
    [SerializeOrder(4)]
    public long ExpiresAtUnixMs { get; set; }
}
