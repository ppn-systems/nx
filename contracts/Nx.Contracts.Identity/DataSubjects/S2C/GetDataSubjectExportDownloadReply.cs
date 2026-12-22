// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Identity.DataSubjects.S2C;

/// <summary>
/// Reply to <see cref="C2S.GetDataSubjectExportDownload"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class GetDataSubjectExportDownloadReply : PacketBase<GetDataSubjectExportDownloadReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.GetDataSubjectExportDownloadReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Short-lived presigned download URL (bearer credential; never log).</summary>
    [SerializeOrder(1)]
    public string Url { get; set; } = string.Empty;

    /// <summary>URL expiry as Unix milliseconds (UTC).</summary>
    [SerializeOrder(2)]
    public long ExpiresAtUnixMs { get; set; }

    /// <summary>Suggested file name (<c>member-export-&lt;requestId&gt;.zip</c>).</summary>
    [SerializeOrder(3)]
    public string FileName { get; set; } = string.Empty;
}
