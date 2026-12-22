// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Contracts.Chat.Messages;

/// <summary>
/// Server-side allowlist of internal-chat reaction emoji shared by the server and the clients.
/// </summary>
public static class ReactionEmoji
{
    /// <summary>Maximum number of reactor identifiers carried per chip.</summary>
    public const int MaxReactorIds = 100;

    /// <summary>The six allowed canonical emoji in picker order.</summary>
    public static readonly string[] Allowed =
    [
        "\U0001F44D",
        "\u2764\uFE0F",
        "\U0001F606",
        "\U0001F62E",
        "\U0001F62D",
        "\U0001F621",
    ];

    /// <summary>
    /// Normalizes a requested emoji to its canonical allowlisted form.
    /// </summary>
    /// <param name="value">Requested emoji text.</param>
    /// <param name="canonical">Canonical emoji when accepted; otherwise an empty string.</param>
    /// <returns><see langword="true"/> when <paramref name="value"/> is allowlisted.</returns>
    public static bool TryNormalize(string? value, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrEmpty(value) || value.Length > 16)
        {
            return false;
        }

        if (string.Equals(value, "\u2764", StringComparison.Ordinal))
        {
            canonical = Allowed[1];
            return true;
        }

        for (int i = 0; i < Allowed.Length; i++)
        {
            if (string.Equals(value, Allowed[i], StringComparison.Ordinal))
            {
                canonical = Allowed[i];
                return true;
            }
        }

        return false;
    }
}
