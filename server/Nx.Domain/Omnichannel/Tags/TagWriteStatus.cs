// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Omnichannel.Tags;

/// <summary>Outcome of a tag catalog write in the store.</summary>
public enum TagWriteStatus
{
    /// <summary>The write was applied.</summary>
    Ok = 0,

    /// <summary>The tag does not exist in the organization.</summary>
    NotFound = 1,

    /// <summary>Another active tag already has the same folded name.</summary>
    Conflict = 2,

    /// <summary>The organization already has the maximum number of active tags.</summary>
    LimitReached = 3,
}

/// <summary>Result of creating or updating a tag.</summary>
/// <param name="Status">Write outcome.</param>
/// <param name="Tag">The stored tag when <paramref name="Status"/> is <see cref="TagWriteStatus.Ok"/>.</param>
public readonly record struct TagUpsertResult(TagWriteStatus Status, TagRecord? Tag);
