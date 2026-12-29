// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia.Controls;
using Nx.UI.ViewModels.Workspace.Omnichannel;

namespace Nx.UI.Components.Behaviors;

/// <summary>Groups a whole amount of đồng while it is typed, and keeps the caret behind the digit it was behind.</summary>
internal static class AmountBoxBehavior
{
    /// <summary>Handles <see cref="TextBox.TextChanged"/> of an amount field.</summary>
    internal static void Group(object? sender, TextChangedEventArgs e)
    {
        if (sender is not TextBox box)
        {
            return;
        }

        string text = box.Text ?? string.Empty;
        string grouped = CustomerCareText.Group(text);
        if (string.Equals(grouped, text, StringComparison.Ordinal))
        {
            return;
        }

        int digits = 0;
        for (int i = 0; i < Math.Min(box.CaretIndex, text.Length); i++)
        {
            digits += char.IsAsciiDigit(text[i]) ? 1 : 0;
        }

        box.Text = grouped;
        int caret = 0;
        while (caret < grouped.Length && digits > 0)
        {
            digits -= char.IsAsciiDigit(grouped[caret++]) ? 1 : 0;
        }

        box.CaretIndex = caret;
    }
}
