// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.Core.Text.MessageText;

/// <summary>
/// Expands common ASCII emoticons into Unicode emoji when user preferences enable emoji shortcuts.
/// </summary>
public static class EmojiShortcutExpander
{
    /// <summary>Replaces supported ASCII emoticons in <paramref name="text"/>.</summary>
    public static string Expand(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        return text
            .Replace("<3", "❤️", StringComparison.Ordinal)
            .Replace(":)", "😊", StringComparison.Ordinal)
            .Replace(":D", "😄", StringComparison.Ordinal);
    }
}
