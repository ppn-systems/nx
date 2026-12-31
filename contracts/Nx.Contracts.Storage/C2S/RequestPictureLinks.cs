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
/// Requests finished links to pictures. Opening and downloading take one message.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RequestPictureLinks : PacketBase<RequestPictureLinks>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Most messages of one request.</summary>
    public const int MaxMessageIds = 12;

    /// <inheritdoc />
    public static ushort StaticOpCode => StorageOpCode.RequestPictureLinks;

    /// <summary>Messages whose pictures are asked for.</summary>
    [SerializeOrder(0)]
    public Guid[] MessageIds { get; set; } = [];

    /// <summary>What the links are for.</summary>
    [SerializeOrder(1)]
    public PictureLinkIntent Intent { get; set; }

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.MessageIds, MaxMessageIds))
        {
            failureReason = nameof(this.MessageIds);
            return false;
        }

        failureReason = null;
        return true;
    }
}
