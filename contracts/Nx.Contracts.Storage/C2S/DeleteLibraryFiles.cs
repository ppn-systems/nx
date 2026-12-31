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
/// Deletes files of chat messages. The text beside a file stays. Repeating it changes nothing.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class DeleteLibraryFiles : PacketBase<DeleteLibraryFiles>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Most files of one request.</summary>
    public const int MaxObjectIds = 20;

    /// <inheritdoc />
    public static ushort StaticOpCode => StorageOpCode.DeleteLibraryFiles;

    /// <summary>Files to delete.</summary>
    [SerializeOrder(0)]
    public Guid[] ObjectIds { get; set; } = [];

    /// <summary>Whether the forwarded copies of the files go too.</summary>
    [SerializeOrder(1)]
    public bool WithCopies { get; set; }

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
