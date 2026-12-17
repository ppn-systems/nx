// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.ComponentModel;
using Avalonia.Controls;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.Components.Views;

/// <summary>
/// Responsive 4-zone workspace container adapting between wide desktop 3-pane inbox and narrow mobile stack navigation.
/// </summary>
public sealed partial class WorkspaceView : UserControl
{
    private const double CompactBreakpointWidth = 780.0;
    private AppShellViewModel? _shell;
    private WorkspaceViewModel? _workspace;

    /// <summary>Initializes a new <see cref="WorkspaceView"/>.</summary>
    public WorkspaceView()
    {
        this.InitializeComponent();
        this.DataContextChanged += this.OnDataContextChanged;
        this.SizeChanged += this.OnSizeChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        _shell?.PropertyChanged -= this.OnShellPropertyChanged;

        _shell = this.DataContext as AppShellViewModel;
        _shell?.PropertyChanged += this.OnShellPropertyChanged;

        this.HookWorkspace(_shell?.ActiveWorkspace);
        this.UpdateResponsiveLayout();
    }

    private void OnShellPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.Equals(e.PropertyName, nameof(AppShellViewModel.ActiveWorkspace), StringComparison.Ordinal))
        {
            this.HookWorkspace(_shell?.ActiveWorkspace);
            this.UpdateResponsiveLayout();
        }
    }

    private void HookWorkspace(WorkspaceViewModel? workspace)
    {
        _workspace?.PropertyChanged -= this.OnWorkspacePropertyChanged;

        _workspace = workspace;
        _workspace?.PropertyChanged += this.OnWorkspacePropertyChanged;
    }

    private void OnWorkspacePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.Equals(e.PropertyName, nameof(WorkspaceViewModel.IsMobileConversationOpen), StringComparison.Ordinal)
            || string.Equals(e.PropertyName, nameof(WorkspaceViewModel.IsDetailsPaneOpen), StringComparison.Ordinal))
        {
            this.UpdateResponsiveLayout();
        }
    }

    private void OnSizeChanged(object? sender, SizeChangedEventArgs e) => this.UpdateResponsiveLayout();

    private void UpdateResponsiveLayout()
    {
        bool isCompact = this.Bounds.Width > 0 && this.Bounds.Width < CompactBreakpointWidth;
        this.TimelineView.SetCompactMode(isCompact);

        if (!isCompact)
        {
            this.ListPaneHost.IsVisible = true;
            this.ListPaneHost.Width = 316;
            Grid.SetColumn(this.ListPaneHost, 1);
            Grid.SetColumnSpan(this.ListPaneHost, 1);

            this.TimelinePaneHost.IsVisible = true;
            Grid.SetColumn(this.TimelinePaneHost, 2);
            Grid.SetColumnSpan(this.TimelinePaneHost, 1);

            this.DetailsPaneHost.IsVisible = _workspace?.IsDetailsPaneOpen ?? false;
            return;
        }

        bool showConversation = _workspace?.IsMobileConversationOpen ?? false;
        this.DetailsPaneHost.IsVisible = false;
        this.ListPaneHost.IsVisible = !showConversation;
        this.TimelinePaneHost.IsVisible = showConversation;

        if (!showConversation)
        {
            this.ListPaneHost.Width = double.NaN;
            Grid.SetColumn(this.ListPaneHost, 1);
            Grid.SetColumnSpan(this.ListPaneHost, 3);
        }
        else
        {
            Grid.SetColumn(this.TimelinePaneHost, 1);
            Grid.SetColumnSpan(this.TimelinePaneHost, 3);
        }
    }
}
