// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Storage.C2S;

/// <summary>
/// Requests a finished upload link to the object store. Only the purposes the server lists for links are accepted.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RequestObjectUploadLink : PacketBase<RequestObjectUploadLink>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="OriginalFileName"/>, as in <see cref="RequestObjectUploadTicket"/>.</summary>
    public const int MaxOriginalFileName = RequestObjectUploadTicket.MaxOriginalFileName;

    /// <summary>Wire-level bound for <see cref="ContentType"/>, as in <see cref="RequestObjectUploadTicket"/>.</summary>
    public const int MaxContentType = RequestObjectUploadTicket.MaxContentType;

    /// <inheritdoc />
    public static ushort StaticOpCode => StorageOpCode.RequestObjectUploadLink;

    /// <summary>Storage object purpose.</summary>
    [SerializeOrder(0)]
    public StorageObjectPurpose Purpose { get; set; } = StorageObjectPurpose.OrganizationLogo;

    /// <summary>Original client file name stored as metadata only.</summary>
    [SerializeOrder(1)]
    public string OriginalFileName { get; set; } = string.Empty;

    /// <summary>Declared MIME content type.</summary>
    [SerializeOrder(2)]
    public string ContentType { get; set; } = string.Empty;

    /// <summary>Declared byte length of the object.</summary>
    [SerializeOrder(3)]
    public long SizeBytes { get; set; }

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.OriginalFileName, MaxOriginalFileName))
        {
            failureReason = "OriginalFileName exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.ContentType, MaxContentType))
        {
            failureReason = "ContentType exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
