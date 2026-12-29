// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Nx.UI.ViewModels.Workspace.Conversations;

/// <summary>One choice of the inbox filter panel: a text, whether it is the chosen one, and what a tap does.</summary>
public sealed partial class InboxChoiceViewModel : ObservableObject
{
    internal InboxChoiceViewModel(Action select) => this.SelectCommand = new RelayCommand(select);

    /// <summary>Localized text.</summary>
    [ObservableProperty]
    public partial string Text { get; internal set; } = string.Empty;

    /// <summary>True when this is the chosen one.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; internal set; }

    /// <summary>Chooses it.</summary>
    public IRelayCommand SelectCommand { get; }
}
