// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Storage.S2C;

/// <summary>
/// Server reply containing the allocated object identifier and a finished upload link. The link is a credential.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RequestObjectUploadLinkReply : PacketBase<RequestObjectUploadLinkReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => StorageOpCode.RequestObjectUploadLinkReply;

    /// <summary>Operation status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Server-generated object identifier (UUIDv7).</summary>
    [SerializeOrder(1)]
    public Guid ObjectId { get; set; }

    /// <summary>Signed URL of the object store; the bytes are sent to it with a PUT.</summary>
    [SerializeOrder(2)]
    public string Url { get; set; } = string.Empty;

    /// <summary>The content type the server normalized, which the PUT must declare.</summary>
    [SerializeOrder(3)]
    public string ContentType { get; set; } = string.Empty;

    /// <summary>The further signed headers of the PUT.</summary>
    [SerializeOrder(4)]
    public StorageLinkHeaderWire[] Headers { get; set; } = [];
}
