// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Omnichannel.C2S;

/// <summary>
/// Sets the tag display order. Replies with <c>MutationResult</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ReorderTags : PacketBase<ReorderTags>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="TagIds"/>; must equal twice <c>TagService.MaxActiveTags</c>.</summary>
    public const int MaxTagIds = 400;

    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ReorderTags;

    /// <summary>Tags in the new order.</summary>
    [SerializeOrder(0)]
    public Guid[] TagIds { get; set; } = [];

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.TagIds, MaxTagIds))
        {
            failureReason = "TagIds exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
