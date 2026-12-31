// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.VisualTree;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Composer.Suggestions;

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
    /// Commits the active composition of <paramref name="textBox"/> so that Send includes the word being typed.
    /// Moving focus to <paramref name="focusParking"/> (a non-text ancestor) ends the native composition; without that the
    /// input method still holds its own copy (iOS, Windows, macOS) and can insert the word again. The text is written
    /// only after that, and focus returns to <paramref name="textBox"/> so the on-screen keyboard stays open.
    /// Returns <see langword="false"/>, touching nothing, when there is no composition (always the case on Android).
    /// </summary>
    public static bool CommitComposition(TextBox textBox, InputElement focusParking)
    {
        ArgumentNullException.ThrowIfNull(textBox);
        ArgumentNullException.ThrowIfNull(focusParking);

        string? preedit = textBox.FindDescendantOfType<TextPresenter>()?.PreeditText;
        if (string.IsNullOrEmpty(preedit))
        {
            return false;
        }

        // Read before focus leaves: losing focus clears both the preedit and the selection.
        bool hasSelection = textBox.SelectionStart != textBox.SelectionEnd;
        (string text, int caret) = ComposerCommit.Apply(
            textBox.Text ?? string.Empty,
            hasSelection ? textBox.SelectionStart : textBox.CaretIndex,
            hasSelection ? textBox.SelectionEnd : textBox.CaretIndex,
            preedit);

        bool wasFocusable = focusParking.Focusable;
        focusParking.Focusable = true;
        try
        {
            if (!focusParking.Focus())
            {
                return false;
            }

            textBox.SetCurrentValue(TextBox.TextProperty, text);
            _ = textBox.Focus();
            textBox.CaretIndex = caret;
            textBox.SelectionStart = caret;
            textBox.SelectionEnd = caret;
            return true;
        }
        finally
        {
            focusParking.Focusable = wasFocusable;
        }
    }

    /// <summary>
    /// Routes Up/Down/Escape/Tab/Enter to the channel mention picker while it is open and no composition is active.
    /// Returns <see langword="true"/> when the key was consumed.
    /// </summary>
    public static bool TryRouteMentionPickerKey(TextBox textBox, KeyEventArgs e, ChannelMentionPickerViewModel picker, Func<bool> accept)
    {
        if (e is not null && e.Key == Key.Back)
        {
            return false;
        }

        ArgumentNullException.ThrowIfNull(textBox);
        ArgumentNullException.ThrowIfNull(e);
        ArgumentNullException.ThrowIfNull(picker);
        ArgumentNullException.ThrowIfNull(accept);

        if (!picker.IsOpen || IsComposing(textBox))
        {
            return false;
        }

        if ((e.Key == Key.Down || e.Key == Key.Up) && picker.Candidates.Count > 0)
        {
            if (e.Key == Key.Down)
            {
                picker.MoveNext();
            }
            else
            {
                picker.MovePrevious();
            }

            e.Handled = true;
            return true;
        }

        if (e.Key == Key.Escape)
        {
            picker.Close();
            e.Handled = true;
            return true;
        }

        if ((e.Key == Key.Tab || e.Key == Key.Enter) && (e.Key == Key.Tab || e.KeyModifiers == KeyModifiers.None) && accept())
        {
            e.Handled = true;
            return true;
        }

        return false;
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
            // The key stays taken when the composer cannot send, so it writes no line break into the message.
            if (sendCommand is not null)
            {
                sendCommand.Execute(null);
                e.Handled = true;
            }

            return;
        }

        if (e.Key == Key.Escape && escapeCommand is not null && escapeCommand.CanExecute(null))
        {
            escapeCommand.Execute(null);
            e.Handled = true;
        }
    }
}
