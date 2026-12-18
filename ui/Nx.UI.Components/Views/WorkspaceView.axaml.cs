// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Nx.UI.Components.Behaviors;
using Nx.UI.ViewModels.Settings;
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
    private SettingsViewModel? _settings;
    private WorkspaceViewModel? _workspace;

    /// <summary>Initializes a new <see cref="WorkspaceView"/>.</summary>
    public WorkspaceView()
    {
        this.InitializeComponent();
        this.DataContextChanged += this.OnDataContextChanged;
        this.DetachedFromVisualTree += this.OnDetachedFromVisualTree;
        this.SizeChanged += this.OnSizeChanged;
        this.AddHandler(KeyDownEvent, this.OnWorkspaceKeyDown, RoutingStrategies.Tunnel);
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        _shell?.PropertyChanged -= this.OnShellPropertyChanged;
        _settings?.PropertyChanged -= this.OnSettingsPropertyChanged;

        _shell = this.DataContext as AppShellViewModel;
        _shell?.PropertyChanged += this.OnShellPropertyChanged;

        _settings = _shell?.Settings;
        _settings?.PropertyChanged += this.OnSettingsPropertyChanged;

        this.HookWorkspace(_shell?.ActiveWorkspace);
        this.UpdateResponsiveLayout();
    }

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _shell?.PropertyChanged -= this.OnShellPropertyChanged;
        _settings?.PropertyChanged -= this.OnSettingsPropertyChanged;
        _workspace?.PropertyChanged -= this.OnWorkspacePropertyChanged;
    }

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.Equals(e.PropertyName, nameof(SettingsViewModel.IsOpen), StringComparison.Ordinal)
            && _settings?.IsOpen == true)
        {
            this.SettingsGearButton.Flyout?.Hide();
        }
    }

    private void OnWorkspaceKeyDown(object? sender, KeyEventArgs e)
    {
        if (_shell is null
            || _settings is null
            || _settings.IsOpen
            || _shell.IsWorkspaceLocked
            || _shell.IsShowingChooseServer)
        {
            return;
        }

        if (ShortcutKeyMatcher.IsMatch(
            e,
            _settings.QuickSearchCtrl,
            _settings.QuickSearchAlt,
            _settings.QuickSearchShift,
            _settings.QuickSearchKey))
        {
            TextBox? searchInput = this.ListPaneHost.FindControl<ConversationListView>("ConversationListControl")?
                .FindControl<TextBox>("SearchInput");
            _ = searchInput?.Focus();
            e.Handled = true;
            return;
        }

        if (ShortcutKeyMatcher.IsMatch(
            e,
            _settings.CaptureWindowCtrl,
            _settings.CaptureWindowAlt,
            _settings.CaptureWindowShift,
            _settings.CaptureWindowKey))
        {
            _ = _shell.CaptureScreenCommand.ExecuteAsync(true);
            e.Handled = true;
            return;
        }

        if (ShortcutKeyMatcher.IsMatch(
            e,
            _settings.CaptureCleanCtrl,
            _settings.CaptureCleanAlt,
            _settings.CaptureCleanShift,
            _settings.CaptureCleanKey))
        {
            _ = _shell.CaptureScreenCommand.ExecuteAsync(false);
            e.Handled = true;
        }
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
