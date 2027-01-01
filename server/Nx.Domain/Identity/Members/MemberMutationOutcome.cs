// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Identity.Members;

/// <summary>Result of an atomic member administration mutation in the persistence layer.</summary>
public enum MemberMutationStatus
{
    /// <summary>The mutation was applied and its audit row committed.</summary>
    Applied = 0,

    /// <summary>The target does not exist inside the organization.</summary>
    NotFound = 1,

    /// <summary>The target already was in the requested state; nothing was written.</summary>
    Unchanged = 2,

    /// <summary>The mutation conflicts with an invariant (duplicate email, or the last active owner).</summary>
    Conflict = 3,

    /// <summary>What the change was based on is no longer what is stored; nothing was written.</summary>
    Stale = 4,

    /// <summary>The role catalog is not the one the change was decided on; nothing was written.</summary>
    CatalogChanged = 5,
}

/// <summary>Outcome of a member mutation, including the device sessions it revoked.</summary>
/// <param name="Status">Mutation status.</param>
/// <param name="RevokedSessionIds">Sessions revoked in the same transaction (empty when none).</param>
public readonly record struct MemberMutationOutcome(
    MemberMutationStatus Status,
    IReadOnlyList<DeviceSessionId> RevokedSessionIds)
{
    /// <summary>Creates an outcome with no revoked sessions.</summary>
    public static MemberMutationOutcome Of(MemberMutationStatus status) => new(status, []);
}
