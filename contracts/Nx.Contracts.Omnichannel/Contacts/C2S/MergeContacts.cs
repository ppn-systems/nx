// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Omnichannel.Contacts.C2S;

/// <summary>
/// Folds the source contacts into the target contact of the same organization. Replies with <c>MutationResult</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class MergeContacts : PacketBase<MergeContacts>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="SourceContactIds"/>; must equal <c>ContactService.MaxMergeSources</c>.</summary>
    public const int MaxSourceContactIds = 10;

    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.MergeContacts;

    /// <summary>Surviving contact identifier.</summary>
    [SerializeOrder(0)]
    public Guid TargetContactId { get; set; }

    /// <summary>Contacts folded into the survivor (at most ten).</summary>
    [SerializeOrder(1)]
    public Guid[] SourceContactIds { get; set; } = [];

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.SourceContactIds, MaxSourceContactIds))
        {
            failureReason = "SourceContactIds exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
