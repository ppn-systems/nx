// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.ViewModels.Workspace.Composer.Suggestions;

/// <summary>
/// Item in the composer <c>@</c> mention or <c>/</c> quick-reply autocomplete popup.
/// </summary>
public sealed class ComposerSuggestionItemViewModel
{
    /// <summary>Initializes a new <see cref="ComposerSuggestionItemViewModel"/>.</summary>
    public ComposerSuggestionItemViewModel(
        ComposerSuggestionKind kind,
        string triggerToken,
        string title,
        string subtitle,
        string replacementText,
        Guid? targetMemberId = null)
    {
        this.Kind = kind;
        this.TriggerToken = triggerToken;
        this.Title = title;
        this.Subtitle = subtitle;
        this.ReplacementText = replacementText;
        this.TargetMemberId = targetMemberId;
    }

    /// <summary>Suggestion kind.</summary>
    public ComposerSuggestionKind Kind { get; }

    /// <summary>Trigger prefix (<c>@</c> or <c>/</c>).</summary>
    public string TriggerToken { get; }

    /// <summary>Primary display label.</summary>
    public string Title { get; }

    /// <summary>Secondary description or snippet preview.</summary>
    public string Subtitle { get; }

    /// <summary>Text inserted into the composer on selection.</summary>
    public string ReplacementText { get; }

    /// <summary>Optional target member ID when <see cref="Kind"/> is <see cref="ComposerSuggestionKind.Mention"/>.</summary>
    public Guid? TargetMemberId { get; }
}
