// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using CommunityToolkit.Mvvm.Input;

namespace Nx.UI.ViewModels.Workspace.Timeline.MessageActions;

/// <summary>
/// Interactive emoji reaction chip attached to a message bubble.
/// </summary>
public sealed class ReactionChipViewModel
{
    /// <summary>Initializes a new <see cref="ReactionChipViewModel"/>.</summary>
    public ReactionChipViewModel(string emoji, int count, bool reactedByMe, IRelayCommand toggleCommand)
    {
        this.Emoji = emoji;
        this.Count = count;
        this.ReactedByMe = reactedByMe;
        this.ToggleCommand = toggleCommand;
    }

    /// <summary>Emoji character or shortcode.</summary>
    public string Emoji { get; }

    /// <summary>Number of members who reacted with this emoji.</summary>
    public int Count { get; }

    /// <summary>Whether the current member reacted with this emoji.</summary>
    public bool ReactedByMe { get; }

    /// <summary>Command toggling the current member's reaction.</summary>
    public IRelayCommand ToggleCommand { get; }
}
