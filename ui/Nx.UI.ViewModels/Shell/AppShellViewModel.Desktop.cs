// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.ViewModels.Shell.Notifications;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.ViewModels.Shell;

/// <summary>What the desktop around the window needs: the unread signal, notifications and coming to the front.</summary>
public sealed partial class AppShellViewModel
{
    private readonly DesktopAlerts? _alerts;

    /// <summary>True while an attached account has a priority badge, the number the server rail shows.</summary>
    [ObservableProperty]
    public partial bool HasUnread { get; private set; }

    /// <summary>Optional desktop callback that brings the window to the front, set by the head's shell.</summary>
    public Action? BringToFrontRequested { get; set; }

    /// <summary>Closes the photo viewer, whose window would stay open behind a hidden one.</summary>
    public void ClosePhotoViewers()
    {
        foreach (WorkspaceViewModel workspace in _scopes.Values)
        {
            workspace.MessageTimeline.PhotoViewer.IsOpen = false;
        }
    }

    /// <summary>The window was hidden instead of closed; the first time the member is told that the app keeps running.</summary>
    public void NoteHiddenToTray()
    {
        if (_alerts is not null && this.Settings.TakeKeepsRunningHint())
        {
            _alerts.ShowKeepsRunning();
        }
    }

    private DesktopAlerts? CreateDesktopAlerts(IDesktopNotifier? notifier)
        => notifier is null
            ? null
            : new DesktopAlerts(notifier, _loc, _time, _dispatcher, this.DescribeAlert, this.OpenAlert, () => this.BringToFrontRequested?.Invoke());

    private AlertSubject? DescribeAlert(string scopeKey, Guid roomId)
        => _scopes.TryGet(scopeKey, out WorkspaceViewModel? workspace) && workspace is not null
            ? new AlertSubject(workspace.Account.OrganizationId, workspace.IsCustomerRoom(roomId))
            : null;

    private void OpenAlert(PushTarget target)
    {
        if (_disposed)
        {
            return;
        }

        this.BringToFrontRequested?.Invoke();
        _ = this.OpenPushTargetAsync(target);
    }

    private void OnServerRailChanged()
    {
        this.OnPropertyChanged(nameof(this.HasMultipleServers));
        this.HasUnread = this.Servers.Any(static server => server.BadgeCount > 0);
    }
}
