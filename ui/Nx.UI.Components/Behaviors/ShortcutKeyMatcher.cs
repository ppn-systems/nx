// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia.Input;

namespace Nx.UI.Components.Behaviors;

/// <summary>
/// Matches Avalonia <see cref="KeyEventArgs"/> against user-configured shortcut modifiers and primary keys.
/// </summary>
public static class ShortcutKeyMatcher
{
    /// <summary>Returns <see langword="true"/> when <paramref name="e"/> matches the configured shortcut.</summary>
    public static bool IsMatch(
        KeyEventArgs e,
        bool requireCtrl,
        bool requireAlt,
        bool requireShift,
        string? configuredKey)
    {
        ArgumentNullException.ThrowIfNull(e);

        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) != requireCtrl
            || e.KeyModifiers.HasFlag(KeyModifiers.Alt) != requireAlt
            || e.KeyModifiers.HasFlag(KeyModifiers.Shift) != requireShift)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(configuredKey))
        {
            return false;
        }

        string target = configuredKey.Trim().ToUpperInvariant()[..1];
        string keyName = e.Key.ToString();

        if (string.Equals(keyName, target, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (target.Length == 1 && target[0] is >= '0' and <= '9')
        {
            return string.Equals(keyName, "D" + target, StringComparison.OrdinalIgnoreCase)
                || string.Equals(keyName, "NumPad" + target, StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }
}
