// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Identity.Audit;

/// <summary>
/// Packable wire form of one audit log entry (identifiers, display names and a small detail document only).
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class AuditEntryWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static AuditEntryWire Create() => new();

    /// <summary>Audit entry identifier (UUIDv7, also the keyset cursor).</summary>
    [SerializeOrder(0)]
    public Guid Id { get; set; }

    /// <summary>Event time as Unix milliseconds (UTC).</summary>
    [SerializeOrder(1)]
    public long CreatedAtUnixMs { get; set; }

    /// <summary>Audit action.</summary>
    [SerializeOrder(2)]
    public AuditAction Action { get; set; }

    /// <summary>Acting member, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(3)]
    public Guid ActorMemberId { get; set; }

    /// <summary>Acting member display name resolved at read time, or empty.</summary>
    [SerializeOrder(4)]
    public string ActorDisplayName { get; set; } = string.Empty;

    /// <summary>Kind of the target object.</summary>
    [SerializeOrder(5)]
    public AuditTargetKind TargetKind { get; set; }

    /// <summary>Target object identifier, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(6)]
    public Guid TargetId { get; set; }

    /// <summary>Target member, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(7)]
    public Guid TargetMemberId { get; set; }

    /// <summary>
    /// Name of the target resolved at read time: the target member's display name, or the name of the target role,
    /// organization unit, tag or shared quick reply (then <see cref="TargetMemberId"/> is empty). Empty when there is none.
    /// </summary>
    [SerializeOrder(8)]
    public string TargetDisplayName { get; set; } = string.Empty;

    /// <summary>Small JSON detail document (role slugs, permission nodes, priority), or empty.</summary>
    [SerializeOrder(9)]
    public string Detail { get; set; } = string.Empty;
}
