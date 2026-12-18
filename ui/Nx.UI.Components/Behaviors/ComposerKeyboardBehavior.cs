// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace Nx.UI.Components.Behaviors;

/// <summary>
/// Vietnamese IME-safe keyboard handling for the multiline message composer.
/// Never intercepts <see cref="Key.Back"/> (UniKey/EVKey synthetic backspaces) and never triggers send
/// while a <see cref="TextPresenter.PreeditText"/> composition is active.
/// </summary>
public static class ComposerKeyboardBehavior
{
    /// <summary>Returns <see langword="true"/> when an IME composition preedit is currently active on <paramref name="textBox"/>.</summary>
    public static bool IsComposing(TextBox textBox)
    {
        ArgumentNullException.ThrowIfNull(textBox);
        TextPresenter? presenter = textBox.FindDescendantOfType<TextPresenter>();
        return presenter is not null && !string.IsNullOrEmpty(presenter.PreeditText);
    }

    /// <summary>
    /// Handles <c>Enter</c> (send) vs <c>Shift+Enter</c> (newline) and <c>Escape</c> (cancel quote/suggestions)
    /// while preserving Vietnamese IME composition.
    /// </summary>
    public static void HandleComposerKeyDown(
        TextBox textBox,
        KeyEventArgs e,
        ICommand? sendCommand,
        ICommand? escapeCommand,
        bool sendOnEnter = true)
    {
        ArgumentNullException.ThrowIfNull(textBox);
        ArgumentNullException.ThrowIfNull(e);

        // Rule 1: Never touch Backspace so UniKey/EVKey/OpenKey synthetic backspaces work reliably.
        if (e.Key == Key.Back)
        {
            return;
        }

        // Rule 2: Never hijack Enter/Escape while an OS IME preedit composition is active.
        if (IsComposing(textBox))
        {
            return;
        }

        bool shouldSend = sendOnEnter
            ? e.Key == Key.Enter && !e.KeyModifiers.HasFlag(KeyModifiers.Shift)
            : e.Key == Key.Enter && (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta));

        if (shouldSend)
        {
            if (sendCommand is not null && sendCommand.CanExecute(null))
            {
                sendCommand.Execute(null);
            }

            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && escapeCommand is not null && escapeCommand.CanExecute(null))
        {
            escapeCommand.Execute(null);
            e.Handled = true;
        }
    }
}
