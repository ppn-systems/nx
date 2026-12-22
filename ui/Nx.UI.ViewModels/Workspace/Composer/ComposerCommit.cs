// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.ViewModels.Workspace.Composer;

/// <summary>
/// The composer text as it is after an IME composition is committed. The Send state and the commit step both use it.
/// </summary>
public static class ComposerCommit
{
    /// <summary>Replaces the selection of <paramref name="text"/> with <paramref name="preedit"/>.</summary>
    /// <param name="text">Committed composer text.</param>
    /// <param name="selectionStart">One end of the selection, or the caret.</param>
    /// <param name="selectionEnd">The other end of the selection, or the caret.</param>
    /// <param name="preedit">Composition text to commit.</param>
    /// <returns>The committed text and the caret position after the inserted composition.</returns>
    public static (string Text, int Caret) Apply(string text, int selectionStart, int selectionEnd, string preedit)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(preedit);

        int start = Math.Clamp(Math.Min(selectionStart, selectionEnd), 0, text.Length);
        int end = Math.Clamp(Math.Max(selectionStart, selectionEnd), 0, text.Length);
        return (string.Concat(text.AsSpan(0, start), preedit, text.AsSpan(end)), start + preedit.Length);
    }
}
