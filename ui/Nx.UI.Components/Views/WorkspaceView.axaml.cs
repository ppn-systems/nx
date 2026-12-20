// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Nx.UI.Components.Behaviors;
using Nx.UI.Components.Services;
using Nx.UI.Components.Windows;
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
    private ProfileModalViewModel? _profile;
    private WorkspaceViewModel? _workspace;
    private PhotoViewerWindow? _photoViewerWindow;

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
        _profile?.PropertyChanged -= this.OnProfilePropertyChanged;

        _shell = this.DataContext as AppShellViewModel;
        _shell?.PropertyChanged += this.OnShellPropertyChanged;

        _settings = _shell?.Settings;
        _settings?.PropertyChanged += this.OnSettingsPropertyChanged;

        _profile = _shell?.Profile;
        _profile?.PropertyChanged += this.OnProfilePropertyChanged;

        this.HookWorkspace(_shell?.ActiveWorkspace);
        this.UpdateResponsiveLayout();
    }

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _shell?.PropertyChanged -= this.OnShellPropertyChanged;
        _settings?.PropertyChanged -= this.OnSettingsPropertyChanged;
        _profile?.PropertyChanged -= this.OnProfilePropertyChanged;
        _workspace?.PropertyChanged -= this.OnWorkspacePropertyChanged;
        _workspace?.PhotoViewer.PropertyChanged -= this.OnPhotoViewerPropertyChanged;
        _workspace?.DetailsDrawer.PropertyChanged -= this.OnDetailsDrawerPropertyChanged;
        _workspace?.OpenExternalUriRequested -= this.OnOpenExternalUriRequested;
        _photoViewerWindow?.Close();
        _photoViewerWindow = null;
    }

    private void OnProfilePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.Equals(e.PropertyName, nameof(ProfileModalViewModel.IsOpen), StringComparison.Ordinal)
            && _profile?.IsOpen == true)
        {
            this.HideRailFlyouts();
        }
    }

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.Equals(e.PropertyName, nameof(SettingsViewModel.IsOpen), StringComparison.Ordinal)
            && _settings?.IsOpen == true)
        {
            this.HideRailFlyouts();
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
            TextBox? searchInput = _workspace?.IsContactsSection == true
                ? this.ContactsPaneHost.FindControl<TextBox>("ContactsSidebarSearchInput")
                : this.ListPaneHost.FindControl<ConversationListView>("ConversationListControl")?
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

        if (e.Key == Key.V
            && (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta))
            && e.Source is not TextBox
            && _workspace is not null)
        {
            _ = _workspace.TryPasteMediaFromClipboardAsync();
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
            this.HideRailFlyouts();
            this.HookWorkspace(_shell?.ActiveWorkspace);
            this.UpdateResponsiveLayout();
        }
        else if (string.Equals(e.PropertyName, nameof(AppShellViewModel.IsCompactLayout), StringComparison.Ordinal))
        {
            this.UpdateResponsiveLayout();
        }
        else if (string.Equals(e.PropertyName, nameof(AppShellViewModel.IsShowingChooseServer), StringComparison.Ordinal))
        {
            this.HideRailFlyouts();
        }
    }

    private void HideRailFlyouts()
    {
        this.AvatarMenuButton.Flyout?.Hide();
        this.SettingsGearButton.Flyout?.Hide();
    }

    private void OnDetailsDrawerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DetailsDrawerViewModel.SubPane))
        {
            this.UpdateResponsiveLayout();
        }
    }

    private void HookWorkspace(WorkspaceViewModel? workspace)
    {
        _workspace?.PropertyChanged -= this.OnWorkspacePropertyChanged;
        _workspace?.PhotoViewer.PropertyChanged -= this.OnPhotoViewerPropertyChanged;
        _workspace?.DetailsDrawer.PropertyChanged -= this.OnDetailsDrawerPropertyChanged;
        _workspace?.OpenExternalUriRequested -= this.OnOpenExternalUriRequested;

        _workspace = workspace;
        if (_workspace is not null)
        {
            _workspace.PropertyChanged += this.OnWorkspacePropertyChanged;
            _workspace.PhotoViewer.UseExternalWindow = Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime;
            _workspace.PhotoViewer.PropertyChanged += this.OnPhotoViewerPropertyChanged;
            _workspace.DetailsDrawer.PropertyChanged += this.OnDetailsDrawerPropertyChanged;
            _workspace.OpenExternalUriRequested += this.OnOpenExternalUriRequested;
        }
    }

    private void OnOpenExternalUriRequested(string rawUrl)
        => _ = ExternalUriLauncher.TryLaunchRawAsync(this, rawUrl);

    private void OnPhotoViewerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_workspace is null
            || !string.Equals(e.PropertyName, nameof(PhotoViewerViewModel.IsOpen), StringComparison.Ordinal))
        {
            return;
        }

        if (_workspace.PhotoViewer.IsOpen && _workspace.PhotoViewer.UseExternalWindow)
        {
            if (_photoViewerWindow is null)
            {
                PhotoViewerWindow window = new(_workspace.PhotoViewer);
                window.Closed += (_, _) => _photoViewerWindow = null;
                _photoViewerWindow = window;
                if (TopLevel.GetTopLevel(this) is Window owner)
                {
                    window.Show(owner);
                }
                else
                {
                    window.Show();
                }
            }
            else
            {
                _photoViewerWindow.Activate();
            }
        }
    }

    private void OnWorkspacePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.Equals(e.PropertyName, nameof(WorkspaceViewModel.IsMobileConversationOpen), StringComparison.Ordinal)
            || string.Equals(e.PropertyName, nameof(WorkspaceViewModel.IsMobileDetailsOpen), StringComparison.Ordinal)
            || string.Equals(e.PropertyName, nameof(WorkspaceViewModel.IsDetailsPaneOpen), StringComparison.Ordinal)
            || string.Equals(e.PropertyName, nameof(WorkspaceViewModel.IsCompactLayout), StringComparison.Ordinal)
            || string.Equals(e.PropertyName, nameof(WorkspaceViewModel.ActiveSection), StringComparison.Ordinal))
        {
            this.UpdateResponsiveLayout();
        }
    }

    private void OnSizeChanged(object? sender, SizeChangedEventArgs e) => this.UpdateResponsiveLayout();

    private void UpdateResponsiveLayout()
    {
        bool isCompact = _shell?.IsCompactLayout
            ?? (this.Bounds.Width > 0 && this.Bounds.Width < CompactBreakpointWidth);
        this.TimelineView.SetCompactMode(isCompact);

        if (_workspace?.IsPersonalMeSection == true)
        {
            this.MobileMePaneHost.IsVisible = true;
            this.ContactsPaneHost.IsVisible = false;
            this.ListPaneHost.IsVisible = false;
            this.TimelinePaneHost.IsVisible = false;
            this.DetailsPaneHost.IsVisible = false;
            return;
        }

        this.MobileMePaneHost.IsVisible = false;

        if (_workspace?.IsContactsSection == true)
        {
            this.ContactsPaneHost.IsVisible = true;
            this.ListPaneHost.IsVisible = false;
            this.TimelinePaneHost.IsVisible = false;
            this.DetailsPaneHost.IsVisible = false;
            return;
        }

        this.ContactsPaneHost.IsVisible = false;

        if (!isCompact)
        {
            this.ListPaneHost.IsVisible = true;
            this.ListPaneHost.Width = 316;
            Grid.SetColumn(this.ListPaneHost, 1);
            Grid.SetColumnSpan(this.ListPaneHost, 1);

            this.TimelinePaneHost.IsVisible = true;
            Grid.SetColumn(this.TimelinePaneHost, 2);
            Grid.SetColumnSpan(this.TimelinePaneHost, 1);

            this.DetailsPaneHost.Width = DetailsPaneWidths.Resolve(_workspace?.DetailsDrawer.SubPane ?? DetailsSubPane.Overview, this.Bounds.Width);
            Grid.SetColumn(this.DetailsPaneHost, 3);
            Grid.SetColumnSpan(this.DetailsPaneHost, 1);
            this.DetailsPaneHost.IsVisible = _workspace?.IsDetailsPaneOpen ?? false;
            return;
        }

        bool showConversation = _workspace?.IsMobileConversationOpen ?? false;
        bool showDetails = showConversation && (_workspace?.IsMobileDetailsOpen ?? false);

        this.ListPaneHost.IsVisible = !showConversation;
        this.TimelinePaneHost.IsVisible = showConversation && !showDetails;
        this.DetailsPaneHost.IsVisible = showDetails;

        if (showDetails)
        {
            this.DetailsPaneHost.Width = double.NaN;
            Grid.SetColumn(this.DetailsPaneHost, 1);
            Grid.SetColumnSpan(this.DetailsPaneHost, 3);
        }
        else if (!showConversation)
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
