// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Nx.UI.Components.Behaviors;
using Nx.UI.Components.Services;
using Nx.UI.Components.Views.Contacts;
using Nx.UI.Components.Views.Conversations;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Components.Windows;
using Nx.UI.ViewModels.Settings;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Profile;
using Nx.UI.ViewModels.Workspace.Rooms.Details;
using Nx.UI.ViewModels.Workspace.SharedMedia;

namespace Nx.UI.Components.Views.Workspace;

/// <summary>
/// Responsive 4-zone workspace container adapting between wide desktop 3-pane inbox and narrow mobile stack navigation.
/// </summary>
public sealed partial class WorkspaceView : UserControl
{
    private const double CompactBreakpointWidth = 780.0;
    private AppShellViewModel? _shell;
    private SettingsViewModel? _settings;
    private ProfileDialogViewModel? _profile;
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
        _workspace?.Navigation.PropertyChanged -= this.OnNavigationPropertyChanged;
        _workspace?.MessageTimeline.PhotoViewer.PropertyChanged -= this.OnPhotoViewerPropertyChanged;
        _workspace?.OpenExternalUriRequested -= this.OnOpenExternalUriRequested;
        _photoViewerWindow?.Close();
        _photoViewerWindow = null;
    }

    private void OnProfilePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.Equals(e.PropertyName, nameof(ProfileDialogViewModel.IsOpen), StringComparison.Ordinal)
            && _profile?.IsOpen == true)
        {
            NavigationRail.HideFlyouts();
        }
    }

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.Equals(e.PropertyName, nameof(SettingsViewModel.IsOpen), StringComparison.Ordinal)
            && _settings?.IsOpen == true)
        {
            NavigationRail.HideFlyouts();
        }
    }

    private void OnWorkspaceKeyDown(object? sender, KeyEventArgs e)
    {
        if (_shell is null
            || _settings is null
            || _shell.IsShowingChooseServer
            || DialogBehavior.HasOpenDialog(this))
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
            if (_workspace?.Navigation.IsContactsSection == true)
            {
                (ContactsPaneHost.Child as ContactsView)?.FocusSearch();
            }
            else
            {
                _ = ListPaneHost.FindControl<ConversationListView>("ConversationListControl")?
                    .FindControl<TextBox>("SearchInput")?
                    .Focus();
            }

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
            && _workspace is { Navigation.IsCrmSection: false })
        {
            _ = _workspace.MessageComposer.Attachments.TryPasteMediaFromClipboardAsync();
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
            NavigationRail.HideFlyouts();
            this.HookWorkspace(_shell?.ActiveWorkspace);
            this.UpdateResponsiveLayout();
        }
        else if (string.Equals(e.PropertyName, nameof(AppShellViewModel.IsCompactLayout), StringComparison.Ordinal))
        {
            this.UpdateResponsiveLayout();
        }
        else if (string.Equals(e.PropertyName, nameof(AppShellViewModel.IsShowingChooseServer), StringComparison.Ordinal))
        {
            NavigationRail.HideFlyouts();
        }
    }

    private void HookWorkspace(WorkspaceViewModel? workspace)
    {
        _workspace?.Navigation.PropertyChanged -= this.OnNavigationPropertyChanged;
        _workspace?.MessageTimeline.PhotoViewer.PropertyChanged -= this.OnPhotoViewerPropertyChanged;
        _workspace?.OpenExternalUriRequested -= this.OnOpenExternalUriRequested;

        // The viewer window shows the pictures of one account: it does not stay over another's.
        if (!ReferenceEquals(workspace, _workspace))
        {
            _photoViewerWindow?.Close();
            _photoViewerWindow = null;
        }

        _workspace = workspace;
        if (_workspace is not null)
        {
            _workspace.Navigation.PropertyChanged += this.OnNavigationPropertyChanged;
            _workspace.MessageTimeline.PhotoViewer.UseExternalWindow = Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime;
            _workspace.MessageTimeline.PhotoViewer.PropertyChanged += this.OnPhotoViewerPropertyChanged;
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

        if (_workspace.MessageTimeline.PhotoViewer.IsOpen && _workspace.MessageTimeline.PhotoViewer.UseExternalWindow)
        {
            if (_photoViewerWindow is null)
            {
                PhotoViewerWindow window = new(_workspace.MessageTimeline.PhotoViewer);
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

    private void OnNavigationPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.Equals(e.PropertyName, nameof(WorkspaceNavigationViewModel.IsMobileConversationOpen), StringComparison.Ordinal)
            || string.Equals(e.PropertyName, nameof(WorkspaceNavigationViewModel.IsMobileDetailsOpen), StringComparison.Ordinal)
            || string.Equals(e.PropertyName, nameof(WorkspaceNavigationViewModel.IsDetailsPaneOpen), StringComparison.Ordinal)
            || string.Equals(e.PropertyName, nameof(WorkspaceNavigationViewModel.IsCompactLayout), StringComparison.Ordinal)
            || string.Equals(e.PropertyName, nameof(WorkspaceNavigationViewModel.ActiveSection), StringComparison.Ordinal))
        {
            this.UpdateResponsiveLayout();
        }
    }

    private void OnSizeChanged(object? sender, SizeChangedEventArgs e) => this.UpdateResponsiveLayout();

    // The shell has a width only after what it holds was laid out, and says nothing when its answer stays "wide".
    internal void OnShellMeasured() => this.UpdateResponsiveLayout();

    private void UpdateResponsiveLayout()
    {
        bool isCompact = _shell?.IsCompactLayout
            ?? (this.Bounds.Width > 0 && this.Bounds.Width < CompactBreakpointWidth);
        TimelineView.SetCompactMode(isCompact);
        // A phone has nothing beside the list for a line to part it from.
        ListPaneHost.BorderThickness = new Thickness(0, 0, isCompact ? 0 : 1, 0);

        if (_workspace?.Navigation.IsPersonalMeSection == true)
        {
            MobileMePaneHost.IsShown = true;
            CustomerPaneHost.IsShown = false;
            ContactsPaneHost.IsShown = false;
            ListPaneHost.IsVisible = false;
            TimelinePaneHost.IsVisible = false;
            DetailsPaneHost.IsVisible = false;
            return;
        }

        MobileMePaneHost.IsShown = false;

        if (_workspace?.Navigation.IsCrmSection == true)
        {
            CustomerPaneHost.IsShown = true;
            ContactsPaneHost.IsShown = false;
            ListPaneHost.IsVisible = false;
            TimelinePaneHost.IsVisible = false;
            DetailsPaneHost.IsVisible = false;
            return;
        }

        CustomerPaneHost.IsShown = false;

        if (_workspace?.Navigation.IsContactsSection == true)
        {
            ContactsPaneHost.IsShown = true;
            ListPaneHost.IsVisible = false;
            TimelinePaneHost.IsVisible = false;
            DetailsPaneHost.IsVisible = false;
            return;
        }

        ContactsPaneHost.IsShown = false;

        if (!isCompact)
        {
            ListPaneHost.IsVisible = true;
            ListPaneHost.Width = 316;
            Grid.SetColumn(ListPaneHost, 1);
            Grid.SetColumnSpan(ListPaneHost, 1);

            TimelinePaneHost.IsVisible = true;
            Grid.SetColumn(TimelinePaneHost, 2);
            Grid.SetColumnSpan(TimelinePaneHost, 1);

            DetailsPaneHost.Width = DetailsPaneWidths.Resolve(this.Bounds.Width);
            Grid.SetColumn(DetailsPaneHost, 3);
            Grid.SetColumnSpan(DetailsPaneHost, 1);
            DetailsPaneHost.IsVisible = _workspace?.Navigation.IsDetailsPaneOpen ?? false;

            // Wide or compact is the shell's answer, and until the shell's view has a width it is only the default: a
            // phone would build a pane it does not show.
            DetailsPart.IsShown = DetailsPaneHost.IsVisible && (this.FindAncestorOfType<AppShellView>() ?? (Control)this).Bounds.Width > 0;
            return;
        }

        bool showConversation = _workspace?.Navigation.IsMobileConversationOpen ?? false;
        bool showDetails = showConversation && (_workspace?.Navigation.IsMobileDetailsOpen ?? false);

        ListPaneHost.IsVisible = !showConversation;
        TimelinePaneHost.IsVisible = showConversation && !showDetails;
        DetailsPaneHost.IsVisible = showDetails;
        DetailsPart.IsShown = showDetails;

        if (showDetails)
        {
            DetailsPaneHost.Width = double.NaN;
            Grid.SetColumn(DetailsPaneHost, 1);
            Grid.SetColumnSpan(DetailsPaneHost, 3);
        }
        else if (!showConversation)
        {
            ListPaneHost.Width = double.NaN;
            Grid.SetColumn(ListPaneHost, 1);
            Grid.SetColumnSpan(ListPaneHost, 3);
        }
        else
        {
            Grid.SetColumn(TimelinePaneHost, 1);
            Grid.SetColumnSpan(TimelinePaneHost, 3);
        }
    }
}
