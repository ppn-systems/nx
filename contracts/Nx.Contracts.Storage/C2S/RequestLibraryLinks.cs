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
/// Requests finished links to files. Opening and downloading take one file.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RequestLibraryLinks : PacketBase<RequestLibraryLinks>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Most files of one request.</summary>
    public const int MaxObjectIds = 12;

    /// <inheritdoc />
    public static ushort StaticOpCode => StorageOpCode.RequestLibraryLinks;

    /// <summary>Files asked for.</summary>
    [SerializeOrder(0)]
    public Guid[] ObjectIds { get; set; } = [];

    /// <summary>What the links are for.</summary>
    [SerializeOrder(1)]
    public LibraryLinkIntent Intent { get; set; }

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.ObjectIds, MaxObjectIds))
        {
            failureReason = nameof(this.ObjectIds);
            return false;
        }

        failureReason = null;
        return true;
    }
}
