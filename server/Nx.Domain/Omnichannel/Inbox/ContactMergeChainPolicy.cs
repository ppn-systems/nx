// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.Domain.Omnichannel.Inbox;

/// <summary>
/// Reads one contact row inside the asking organization.
/// Returns <see langword="false"/> when no row exists for <paramref name="contactId"/>; otherwise <see langword="true"/>
/// with <paramref name="mergedIntoId"/> set to the row's merge pointer (<see langword="null"/> for a root).
/// </summary>
/// <param name="contactId">The contact id to read.</param>
/// <param name="mergedIntoId">The merge pointer of the row, or <see langword="null"/> for a root.</param>
public delegate bool MergedIntoLookup(Guid contactId, out Guid? mergedIntoId);

/// <summary>
/// Pure merge-chain rule: follows <c>merged_into_id</c> pointers to the surviving root contact. It is the executable
/// specification of the recursive SQL walk and never sees an organization id (the lookup is organization-scoped).
/// </summary>
public static class ContactMergeChainPolicy
{
    /// <summary>The maximum number of hops followed from the start contact (must equal the SQL depth cap).</summary>
    public const int MaxHops = 8;

    /// <summary>
    /// Resolves the root of the merge chain that starts at <paramref name="contactId"/>.
    /// Fails closed: a root further than <see cref="MaxHops"/> hops away (a depth-8 row that still points onward),
    /// a cycle, a missing row and a pointer to an absent or foreign contact all yield <see langword="null"/>.
    /// </summary>
    /// <param name="contactId">Any contact id on the chain.</param>
    /// <param name="lookup">The organization-scoped row reader.</param>
    /// <returns>The root contact id, or <see langword="null"/> when no root is reachable within the cap.</returns>
    public static Guid? ResolveRoot(Guid contactId, MergedIntoLookup lookup)
    {
        ArgumentNullException.ThrowIfNull(lookup);

        Guid current = contactId;
        for (int hops = 0; hops <= MaxHops; hops++)
        {
            if (!lookup(current, out Guid? next))
            {
                return null;
            }

            if (next is not { } following)
            {
                return current;
            }

            if (hops == MaxHops)
            {
                return null;
            }

            current = following;
        }

        return null;
    }
}
