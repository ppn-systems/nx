// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Identity.StaffRecords.C2S;

/// <summary>Asks for a finished upload link for a file of a record. The name travels with the completion.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RequestStaffFileUpload : PacketBase<RequestStaffFileUpload>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="ContentType"/>.</summary>
    public const int MaxContentType = 128;

    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.RequestStaffFileUpload;

    /// <summary>Record id.</summary>
    [SerializeOrder(0)]
    public Guid RecordId { get; set; }

    /// <summary>Declared content type.</summary>
    [SerializeOrder(1)]
    public string ContentType { get; set; } = string.Empty;

    /// <summary>Declared size in bytes.</summary>
    [SerializeOrder(2)]
    public long SizeBytes { get; set; }

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.ContentType, MaxContentType))
        {
            failureReason = "ContentType exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
