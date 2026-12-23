// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.ViewModels.Workspace.Composer;

/// <summary>A text on its way into the composer input, at the caret or in place of the selection.</summary>
public sealed class ComposerInsertion
{
    internal ComposerInsertion(string text, bool replacesAll)
    {
        this.Text = text;
        this.ReplacesAll = replacesAll;
    }

    /// <summary>The text to insert.</summary>
    public string Text { get; }

    /// <summary>True when the whole input is replaced: it held only what the agent typed to find the text.</summary>
    public bool ReplacesAll { get; }

    /// <summary>Set by the View that inserted the text.</summary>
    public bool IsHandled { get; set; }
}
