// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Nx.UI.ViewModels.Workspace.Customers;

/// <summary>One choice of the filter panel of the book.</summary>
public sealed partial class CustomerBookChoiceViewModel : ObservableObject
{
    internal CustomerBookChoiceViewModel(Action choose, Guid id = default, uint colorArgb = 0)
    {
        this.Id = id;
        this.ColorArgb = colorArgb;
        this.ChooseCommand = new RelayCommand(choose);
    }

    /// <summary>The step, tag, member or account it stands for; empty otherwise.</summary>
    public Guid Id { get; }

    /// <summary>Colour of a step; 0 without one.</summary>
    public uint ColorArgb { get; }

    /// <summary>True when a colour is shown.</summary>
    public bool HasColor => this.ColorArgb != 0;

    /// <summary>Its text.</summary>
    [ObservableProperty]
    public partial string Text { get; set; } = string.Empty;

    /// <summary>True when chosen.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>Takes or drops the choice.</summary>
    public IRelayCommand ChooseCommand { get; }
}
