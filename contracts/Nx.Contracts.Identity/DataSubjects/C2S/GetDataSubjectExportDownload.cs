// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.DataSubjects.C2S;

/// <summary>
/// Organization-admin request for a short-lived download URL of a completed export.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class GetDataSubjectExportDownload : PacketBase<GetDataSubjectExportDownload>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.GetDataSubjectExportDownload;

    /// <summary>Export request identifier.</summary>
    [SerializeOrder(0)]
    public Guid RequestId { get; set; }
}
