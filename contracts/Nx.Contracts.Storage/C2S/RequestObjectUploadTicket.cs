// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Storage.C2S;

/// <summary>
/// Requests server authorization and a short-lived upload ticket for S3-compatible object storage.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RequestObjectUploadTicket : PacketBase<RequestObjectUploadTicket>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="OriginalFileName"/>; must equal <c>StorageDomainPolicy.MaxFileNameLength</c> plus <c>WireBounds.TextSlack</c> (the service trims before checking).</summary>
    public const int MaxOriginalFileName = 200 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="ContentType"/>; must equal <c>StorageDomainPolicy.MaxContentTypeLength</c>.</summary>
    public const int MaxContentType = 128;

    /// <inheritdoc />
    public static ushort StaticOpCode => StorageOpCode.RequestObjectUploadTicket;

    /// <summary>Storage object purpose.</summary>
    [SerializeOrder(0)]
    public StorageObjectPurpose Purpose { get; set; } = StorageObjectPurpose.ChatAttachment;

    /// <summary>Target room identifier when <see cref="Purpose"/> is room-scoped, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(1)]
    public Guid RoomId { get; set; }

    /// <summary>Original client file name stored as metadata only (never used as an S3 object key).</summary>
    [SerializeOrder(2)]
    public string OriginalFileName { get; set; } = string.Empty;

    /// <summary>Declared MIME content type.</summary>
    [SerializeOrder(3)]
    public string ContentType { get; set; } = string.Empty;

    /// <summary>Declared byte length of the object.</summary>
    [SerializeOrder(4)]
    public long SizeBytes { get; set; }

    /// <summary>Optional image pixel width, or <c>0</c> for non-image files.</summary>
    [SerializeOrder(5)]
    public int ImageWidth { get; set; }

    /// <summary>Optional image pixel height, or <c>0</c> for non-image files.</summary>
    [SerializeOrder(6)]
    public int ImageHeight { get; set; }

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
