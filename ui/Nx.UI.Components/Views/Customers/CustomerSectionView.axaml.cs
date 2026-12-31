// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.ComponentModel;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Nx.UI.Components.Views.Customers.Pipelines;
using Nx.UI.Components.Views.Filters;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Customers;

namespace Nx.UI.Components.Views.Customers;

/// <summary>The customers section: the board or the list, and beside it the record of the chosen customer.</summary>
public partial class CustomerSectionView : UserControl
{
    private const double RecordWidth = 360;

    private readonly FilterSheetButton _filterButton;
    private WorkspaceNavigationViewModel? _navigation;

    /// <summary>Creates the view.</summary>
    public CustomerSectionView()
    {
        this.InitializeComponent();
        _filterButton = new(CustomerFilterButton, FilterSheetKind.CustomerSteps);
        CustomerPipelineButton.Click += (_, _) => this.ShowPipelineMenu();
        this.DataContextChanged += (_, _) => this.Follow((this.DataContext as WorkspaceViewModel)?.Navigation);
        this.AttachedToVisualTree += (_, _) => this.Follow((this.DataContext as WorkspaceViewModel)?.Navigation);
        this.DetachedFromVisualTree += (_, _) => this.Follow(null);
    }

    /// <summary>The menu last opened from the chooser.</summary>
    public ContextMenu? PipelineMenu { get; private set; }

    // The pipelines, the ones only looked at under their heading, and for who may make their own the way there.
    private void ShowPipelineMenu()
    {
        if (this.DataContext is not WorkspaceViewModel workspace)
        {
            return;
        }

        List<MenuItem> entries = [];
        foreach (CustomerPipelineChoice choice in workspace.Customers.Chooser.Choices)
        {
            if (choice.GroupText.Length > 0)
            {
                entries.Add(new MenuItem { Header = PipelineMenus.Text(choice.GroupText), IsEnabled = false });
            }

            Grid line = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
            line.Children.Add(PipelineMenus.Text(choice.Text));
            TextBlock count = new() { Text = choice.CountText, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(count, 1);
            line.Children.Add(count);
            MenuItem entry = new()
            {
                Header = line,
                ToggleType = MenuItemToggleType.Radio,
                IsChecked = choice.IsSelected,
                Command = workspace.Customers.ChoosePipelineCommand,
                CommandParameter = choice,
            };
            AutomationProperties.SetName(entry, choice.AccessibleName);
            entries.Add(entry);
        }

        if (workspace.Customers.Chooser.OffersMine)
        {
            entries.Add(new MenuItem
            {
                Header = PipelineMenus.Text(workspace.L.PipelineMine),
                Command = workspace.Customers.Pipelines.OpenCommand,
            });
        }

        this.PipelineMenu = PipelineMenus.Open(CustomerPipelineButton, entries, this.PipelineMenu);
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
        _filterButton.Follow(this.DataContext as WorkspaceViewModel);
    }
}
