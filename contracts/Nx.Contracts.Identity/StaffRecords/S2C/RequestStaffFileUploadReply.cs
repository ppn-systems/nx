// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;

namespace Nx.Contracts.Identity.StaffRecords.S2C;

/// <summary>Reply to <see cref="C2S.RequestStaffFileUpload"/>. The link is a credential.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RequestStaffFileUploadReply : PacketBase<RequestStaffFileUploadReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.RequestStaffFileUploadReply;

    /// <summary>Outcome.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Object id to complete the upload with.</summary>
    [SerializeOrder(1)]
    public Guid ObjectId { get; set; }

    /// <summary>Signed URL of the store; the bytes are sent to it with a PUT.</summary>
    [SerializeOrder(2)]
    public string Url { get; set; } = string.Empty;

    /// <summary>The content type the PUT must declare.</summary>
    [SerializeOrder(3)]
    public string ContentType { get; set; } = string.Empty;

    /// <summary>The further signed headers of the PUT.</summary>
    [SerializeOrder(4)]
    public StorageLinkHeaderWire[] Headers { get; set; } = [];
}
