// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.DataSubjects.C2S;

/// <summary>
/// Organization-admin request listing data-subject requests, newest first.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListDataSubjectRequests : PacketBase<ListDataSubjectRequests>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.ListDataSubjectRequests;

    /// <summary>Page size (server clamps 1 to 100).</summary>
    [SerializeOrder(0)]
    public int Limit { get; set; }

    /// <summary>Keyset cursor: return requests older than this id, or empty for the first page.</summary>
    [SerializeOrder(1)]
    public Guid BeforeRequestId { get; set; }
}
