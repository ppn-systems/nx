// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Input.Platform;
using Avalonia.Controls;
using Nx.UI.ViewModels.Workspace.Omnichannel.CustomerCare;

namespace Nx.UI.Components.Behaviors;

/// <summary>Groups a whole amount of dong while it is typed, and keeps the caret behind the digit it was behind.</summary>
internal static class AmountBoxBehavior
{
    /// <summary>Thirteen digits and the four dots between them.</summary>
    private const int MaxLength = CustomerCareText.MaxAmountDigits + ((CustomerCareText.MaxAmountDigits - 1) / 3);

    /// <summary>Groups what is typed into <paramref name="box"/> and takes a paste only when it is a whole amount.</summary>
    internal static void Attach(TextBox box, Action refused)
    {
        box.MaxLength = MaxLength;
        box.TextChanged += Group;
        box.PastingFromClipboard += (_, e) =>
        {
            e.Handled = true;
            _ = PasteAsync(box, refused);
        };
    }

    private static async Task PasteAsync(TextBox box, Action refused)
    {
        if (TopLevel.GetTopLevel(box)?.Clipboard is not { } clipboard
            || await clipboard.TryGetTextAsync().ConfigureAwait(true) is not { } pasted)
        {
            return;
        }

        string text = box.Text ?? string.Empty;
        int start = Math.Clamp(Math.Min(box.SelectionStart, box.SelectionEnd), 0, text.Length);
        int end = Math.Clamp(Math.Max(box.SelectionStart, box.SelectionEnd), 0, text.Length);
        if (!CustomerCareText.TryReadPasted(pasted, out string digits)
            || string.Concat(text.AsSpan(0, start), text.AsSpan(end)).Count(char.IsAsciiDigit) + digits.Length > CustomerCareText.MaxAmountDigits)
        {
            refused();
            return;
        }

        // The whole text at once: a field that is full has no room for the digits before they are grouped.
        box.Text = CustomerCareText.Group(string.Concat(text.AsSpan(0, start), digits, text.AsSpan(end)));
        int behind = text.Take(start).Count(char.IsAsciiDigit) + digits.Length;
        int caret = 0;
        while (caret < box.Text.Length && behind > 0)
        {
            behind -= char.IsAsciiDigit(box.Text[caret++]) ? 1 : 0;
        }

        box.CaretIndex = caret;
    }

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
