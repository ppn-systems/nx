// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using CommunityToolkit.Mvvm.Input;

namespace Nx.UI.ViewModels.Workspace.Timeline.MessageActions;

/// <summary>One entry of the reaction picker flyout of a message bubble.</summary>
public sealed class ReactionChoiceViewModel
{
    /// <summary>Initializes a new <see cref="ReactionChoiceViewModel"/>.</summary>
    public ReactionChoiceViewModel(string emoji, string accessibleName, bool isSelected, IRelayCommand command)
    {
        this.Emoji = emoji;
        this.AccessibleName = accessibleName;
        this.IsSelected = isSelected;
        this.Command = command;
    }

    /// <summary>Glyph shown in the picker.</summary>
    public string Emoji { get; }

    /// <summary>Localized accessible name of the reaction.</summary>
    public string AccessibleName { get; }

    /// <summary>Whether this is the agents' current reaction on the message.</summary>
    public bool IsSelected { get; }

    /// <summary>Command that picks this reaction.</summary>
    public IRelayCommand Command { get; }
}
