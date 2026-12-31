// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Nx.Architecture.Tests.DeadCode;

/// <summary>
/// Finds enum members that no production source names. The compiled code holds a member only as its number, so this
/// reads the source: a member is used where <c>Enum.Member</c> appears in code or markup.
/// </summary>
internal static partial class EnumMemberScanner
{
    /// <summary>Returns <c>Namespace.Enum.Member</c> for each member of <paramref name="enums"/> that <paramref name="sources"/> never name.</summary>
    public static IReadOnlyList<string> FindUnnamed(
        IReadOnlyCollection<Type> enums,
        IEnumerable<string> sources,
        IReadOnlyDictionary<string, string> allowList)
    {
        foreach (KeyValuePair<string, string> entry in allowList)
        {
            if (string.IsNullOrWhiteSpace(entry.Value))
            {
                throw new ArgumentException($"Allow-list entry '{entry.Key}' needs a non-empty reason.", nameof(allowList));
            }
        }

        HashSet<string> named = new(StringComparer.Ordinal);
        foreach (string source in sources)
        {
            // A cref in a comment names a member without using it.
            foreach (Match match in MemberAccess().Matches(Comment().Replace(source, string.Empty)))
            {
                _ = named.Add(match.Groups["type"].Value + "." + match.Groups["member"].Value);
            }
        }

        return
        [
            .. enums
                .SelectMany(static e => Enum.GetNames(e).Select(member => (Short: e.Name + "." + member, Full: e.FullName!.Replace('+', '.') + "." + member)))
                .Where(m => !named.Contains(m.Short) && !allowList.ContainsKey(m.Full))
                .Select(static m => m.Full)
                .Order(StringComparer.Ordinal),
        ];
    }

    // The lookahead lets every pair of a longer chain (a.b.c) be matched.
    [GeneratedRegex(@"\b(?<type>[A-Za-z_]\w*)(?=\.(?<member>[A-Za-z_]\w*))", RegexOptions.CultureInvariant)]
    private static partial Regex MemberAccess();

    [GeneratedRegex(@"^[ \t]*//[^\r\n]*", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex Comment();
}
