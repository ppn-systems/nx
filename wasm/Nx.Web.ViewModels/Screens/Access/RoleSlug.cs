// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Nx.Web.ViewModels.Text;

namespace Nx.Web.ViewModels.Screens.Access;

/// <summary>
/// The code of a new role, made from its name: lowercase letters, digits and single hyphens, as the server accepts it.
/// </summary>
public static class RoleSlug
{
    // Room for "-99" within the server's limit.
    private const int MaxBase = RoleDraft.MaxSlugLength - 3;

    private const string Fallback = "vai-tro";

    /// <summary>The code of <paramref name="name"/> without accents, or an empty string for a blank name.</summary>
    public static string From(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        StringBuilder code = new(name.Length);
        foreach (char c in VietnameseText.Fold(name))
        {
            if (char.IsAsciiLetterOrDigit(c))
            {
                _ = code.Append(c);
            }
            else if (code.Length > 0 && code[^1] != '-')
            {
                _ = code.Append('-');
            }
        }

        if (code.Length > MaxBase)
        {
            code.Length = MaxBase;
        }

        string trimmed = code.ToString().Trim('-');

        // The server asks for two characters at least.
        return trimmed.Length >= 2 ? trimmed : Fallback;
    }

    /// <summary>The first of the code of <paramref name="name"/>, then with -2, -3 and so on, that no one holds.</summary>
    public static string Free(string? name, IEnumerable<string> taken)
    {
        ArgumentNullException.ThrowIfNull(taken);
        string code = From(name);
        if (code.Length == 0)
        {
            return code;
        }

        HashSet<string> used = new(taken, StringComparer.OrdinalIgnoreCase);
        return used.Contains(code)
            ? Enumerable.Range(2, used.Count + 1).Select(n => $"{code}-{n}").First(next => !used.Contains(next))
            : code;
    }
}
