// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.Core.Text.MessageText;

/// <summary>
/// Extracts the first valid HTTP/HTTPS URL from clipboard text for composer link suggestions.
/// </summary>
public static class ClipboardUrlExtractor
{
    /// <summary>Returns the first valid HTTP/HTTPS URL in <paramref name="raw"/>, or <see cref="string.Empty"/>.</summary>
    public static string ExtractFirstHttpUrl(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        string[] tokens = raw.Split([' ', '\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < tokens.Length; i++)
        {
            string candidate = tokens[i].Trim().TrimEnd('.', ',', ';', ')', ']', '"', '\'');
            if ((candidate.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                    || candidate.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                && Uri.TryCreate(candidate, UriKind.Absolute, out Uri? parsed)
                && !string.IsNullOrWhiteSpace(parsed.Host))
            {
                return candidate;
            }
        }

        return string.Empty;
    }
}
