// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.Contracts.Omnichannel.Customers;

namespace Nx.UI.ViewModels.Workspace.Customers;

/// <summary>One filter chip of the customer list.</summary>
public sealed partial class CustomerFilterChipViewModel : ObservableObject
{
    internal CustomerFilterChipViewModel(CustomerListFilter filter) => this.Filter = filter;

    /// <summary>The filter it chooses.</summary>
    public CustomerListFilter Filter { get; }

    /// <summary>Its name.</summary>
    [ObservableProperty]
    public partial string Label { get; set; } = string.Empty;

    /// <summary>How many customers it holds; empty until known.</summary>
    [ObservableProperty]
    public partial string CountText { get; set; } = string.Empty;

    /// <summary>What a screen reader says.</summary>
    [ObservableProperty]
    public partial string AccessibleName { get; set; } = string.Empty;

    /// <summary>True for the chosen filter.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

/// <summary>One choice of the stage filter.</summary>
public sealed partial class CustomerStageOptionViewModel : ObservableObject
{
    internal CustomerStageOptionViewModel(Guid stageId, string text, uint colorArgb, bool isSelected)
    {
        this.StageId = stageId;
        this.Text = text;
        this.ColorArgb = colorArgb;
        this.IsSelected = isSelected;
    }

    /// <summary>The step; empty for all of them.</summary>
    public Guid StageId { get; }

    /// <summary>Name, with count and sum for a step.</summary>
    public string Text { get; }

    /// <summary>Colour of the step.</summary>
    public uint ColorArgb { get; }

    /// <summary>True for the chosen one.</summary>
    public bool IsSelected { get; }

    /// <summary>The pipeline named above this step, when the steps of several are offered; empty otherwise.</summary>
    public string GroupText { get; init; } = string.Empty;
}
