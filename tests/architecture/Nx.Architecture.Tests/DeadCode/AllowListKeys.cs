// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;

namespace Nx.Architecture.Tests.DeadCode;

/// <summary>Matches the keys of a dead-member allow list, <c>Type.Member</c> or the full name, against the members a guard checks.</summary>
internal static class AllowListKeys
{
    /// <summary>Returns the full names of the members that <paramref name="allowList"/> covers.</summary>
    public static HashSet<string> Covered(IReadOnlyDictionary<string, string> allowList, IEnumerable<(string Short, string Full)> members)
    {
        ILookup<string, string> byShort = members.Distinct().ToLookup(static m => m.Short, static m => m.Full, StringComparer.Ordinal);
        HashSet<string> covered = new(StringComparer.Ordinal);
        foreach ((string key, string reason) in allowList)
        {
            if (string.IsNullOrWhiteSpace(reason))
            {
                throw new ArgumentException($"Allow-list entry '{key}' needs a non-empty reason.", nameof(allowList));
            }

            string[] matches = [.. byShort[key].Order(StringComparer.Ordinal)];
            if (matches.Length > 1)
            {
                throw new ArgumentException($"Allow-list entry '{key}' matches {string.Join(" and ", matches)}; write the full name.", nameof(allowList));
            }

            _ = covered.Add(matches.Length == 1 ? matches[0] : key);
        }

        return covered;
    }
}
