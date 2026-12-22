// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.Audit.C2S;

/// <summary>
/// Requests a filtered, keyset-paged page of the organization audit log (newest first).
/// <see cref="Guid.Empty"/> and <c>0</c> mean "not set".
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListAuditLog : PacketBase<ListAuditLog>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.ListAuditLog;

    /// <summary>Only entries by this actor.</summary>
    [SerializeOrder(0)]
    public Guid ActorMemberId { get; set; }

    /// <summary>Only entries of this action (<see cref="AuditAction.None"/> = any).</summary>
    [SerializeOrder(1)]
    public AuditAction Action { get; set; }

    /// <summary>Only entries targeting this member.</summary>
    [SerializeOrder(2)]
    public Guid TargetMemberId { get; set; }

    /// <summary>Inclusive lower bound, Unix milliseconds.</summary>
    [SerializeOrder(3)]
    public long FromUnixMs { get; set; }

    /// <summary>Exclusive upper bound, Unix milliseconds.</summary>
    [SerializeOrder(4)]
    public long ToUnixMs { get; set; }

    /// <summary>Keyset cursor: return only entries older than this entry id.</summary>
    [SerializeOrder(5)]
    public Guid BeforeId { get; set; }

    /// <summary>Maximum entries to return (1..100).</summary>
    [SerializeOrder(6)]
    public int Limit { get; set; }
}
