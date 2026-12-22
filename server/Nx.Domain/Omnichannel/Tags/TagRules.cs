// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.Domain.Omnichannel.Tags;

/// <summary>Pure validation rules for omnichannel tag names.</summary>
public static class TagRules
{
    /// <summary>Minimum tag name length.</summary>
    public const int NameMinLength = 1;

    /// <summary>Maximum tag name length.</summary>
    public const int NameMaxLength = 40;

    /// <summary>Checks that an already trimmed tag name is within the allowed length.</summary>
    /// <param name="trimmedName">Trimmed tag name.</param>
    /// <returns><see langword="true"/> when valid.</returns>
    public static bool IsValidName(string trimmedName)
    {
        ArgumentNullException.ThrowIfNull(trimmedName);

        return trimmedName.Length is >= NameMinLength and <= NameMaxLength;
    }

    /// <summary>
    /// Checks that every requested tag exists and is not archived unless already attached. The first failure wins;
    /// an empty request is <see cref="TagApplyCheck.Ok"/>.
    /// </summary>
    /// <param name="catalog">The organization tag catalog (including archived tags).</param>
    /// <param name="requested">Requested tag ids, in order.</param>
    /// <param name="attached">Tag ids already attached to the conversation.</param>
    /// <returns>The check outcome.</returns>
    public static TagApplyCheck CheckApply(IReadOnlyList<TagRecord> catalog, IReadOnlyList<Guid> requested, IReadOnlySet<Guid> attached)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(requested);
        ArgumentNullException.ThrowIfNull(attached);

        Dictionary<Guid, TagRecord> byId = new(catalog.Count);
        for (int i = 0; i < catalog.Count; i++)
        {
            // First occurrence wins, matching a linear first-match scan.
            _ = byId.TryAdd(catalog[i].Id, catalog[i]);
        }

        for (int i = 0; i < requested.Count; i++)
        {
            if (!byId.TryGetValue(requested[i], out TagRecord? tag))
            {
                return TagApplyCheck.UnknownTag;
            }

            if (tag.Archived && !attached.Contains(tag.Id))
            {
                return TagApplyCheck.ArchivedNotAttached;
            }
        }

        return TagApplyCheck.Ok;
    }
}
