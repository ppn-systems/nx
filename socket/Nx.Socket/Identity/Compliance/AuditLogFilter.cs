// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Identity.Audit;

namespace Nx.Socket.Identity.Compliance;

/// <summary>
/// Filter and paging cursor of one <c>ListAuditLog</c> request. Default (empty) fields mean "any".
/// </summary>
public sealed record AuditLogFilter
{
    /// <summary>Gets the actor member to match, or <see cref="Guid.Empty"/> for any.</summary>
    public Guid ActorMemberId { get; init; }

    /// <summary>Gets the action to match, or <see cref="AuditAction.None"/> for any.</summary>
    public AuditAction Action { get; init; }

    /// <summary>Gets the target member to match, or <see cref="Guid.Empty"/> for any.</summary>
    public Guid TargetMemberId { get; init; }

    /// <summary>Gets the inclusive start in Unix milliseconds, or 0 for no lower bound.</summary>
    public long FromUnixMs { get; init; }

    /// <summary>Gets the exclusive end in Unix milliseconds, or 0 for no upper bound.</summary>
    public long ToUnixMs { get; init; }

    /// <summary>Gets the id of the last row already loaded (next page starts before it), or <see cref="Guid.Empty"/>.</summary>
    public Guid BeforeId { get; init; }

    /// <summary>Gets the page size.</summary>
    public int Limit { get; init; } = 50;

    /// <summary>Gets the actions of which an entry matches one; when empty, <see cref="Action"/> alone counts.</summary>
    public IReadOnlyList<AuditAction> Actions { get; init; } = [];

    /// <summary>
    /// Gets the id of the first row already loaded (the entries directly newer than it are read), or <see cref="Guid.Empty"/>.
    /// Not together with <see cref="BeforeId"/>.
    /// </summary>
    public Guid AfterId { get; init; }
}
