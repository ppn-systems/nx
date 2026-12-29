// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.ComponentModel;
using Avalonia.Controls;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.Components.Views.Customers;

/// <summary>The customers section: the board or the list, and beside it the record of the chosen customer.</summary>
public partial class CustomerSectionView : UserControl
{
    private const double RecordWidth = 360;

    private WorkspaceNavigationViewModel? _navigation;

    /// <summary>Creates the view.</summary>
    public CustomerSectionView()
    {
        this.InitializeComponent();
        this.DataContextChanged += (_, _) => this.Follow((this.DataContext as WorkspaceViewModel)?.Navigation);
        this.AttachedToVisualTree += (_, _) => this.Follow((this.DataContext as WorkspaceViewModel)?.Navigation);
        this.DetachedFromVisualTree += (_, _) => this.Follow(null);
    }

    private void Follow(WorkspaceNavigationViewModel? navigation)
    {
        _navigation?.PropertyChanged -= this.OnNavigationChanged;

        _navigation = navigation;
        _navigation?.PropertyChanged += this.OnNavigationChanged;

        this.Arrange();
    }

    private void OnNavigationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(WorkspaceNavigationViewModel.IsCompactLayout)
            or nameof(WorkspaceNavigationViewModel.IsCustomerRecordOpen))
        {
            this.Arrange();
        }
    }

    // A phone gives the record the whole screen, as its own page.
    private void Arrange()
    {
        bool compact = _navigation?.IsCompactLayout ?? false;
        bool open = _navigation?.IsCustomerRecordOpen ?? false;
        CustomerRecordPart.Width = compact ? double.NaN : RecordWidth;
        Grid.SetColumn(CustomerRecordPart, compact ? 0 : 1);
        Grid.SetColumnSpan(CustomerRecordPart, compact ? 2 : 1);
        CustomerMain.IsVisible = !(compact && open);
    }
}
