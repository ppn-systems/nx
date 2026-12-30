// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Omnichannel.Deals.C2S;

/// <summary>
/// Creates a pipeline, or renames it and changes who uses it.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class UpsertDealPipeline : PacketBase<UpsertDealPipeline>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="Name"/>; the service trims before checking.</summary>
    public const int MaxName = 40 + WireBounds.TextSlack;

    /// <summary>Most members a pipeline may be shared with.</summary>
    public const int MaxMemberIds = 200;

    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.UpsertDealPipeline;

    /// <summary>Pipeline to change; <see cref="Guid.Empty"/> creates.</summary>
    [SerializeOrder(0)]
    public Guid PipelineId { get; set; }

    /// <summary>Pipeline name.</summary>
    [SerializeOrder(1)]
    public string Name { get; set; } = string.Empty;

    /// <summary>On creation: the caller's own pipeline instead of a shared one.</summary>
    [SerializeOrder(2)]
    public bool Personal { get; set; }

    /// <summary>Whether every member may use a shared pipeline; ignored for a personal one.</summary>
    [SerializeOrder(3)]
    public bool ForEverybody { get; set; }

    /// <summary>Members who may use a shared pipeline that is not for everybody; ignored otherwise.</summary>
    [SerializeOrder(4)]
    public Guid[] MemberIds { get; set; } = [];

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.Name, MaxName) || !WireBounds.Within(this.MemberIds, MaxMemberIds))
        {
            failureReason = "A field exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
