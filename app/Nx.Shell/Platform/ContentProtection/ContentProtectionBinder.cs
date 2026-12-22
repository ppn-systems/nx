// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.ComponentModel;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Rooms;

namespace Nx.Shell.Platform.ContentProtection;

/// <summary>
/// Keeps capture protection tied to the visible room: applies <c>true</c> while a block-sharing room is on screen and
/// <c>false</c> on leave, sign-out, lock or server switch (no active workspace). Lives as long as the shell view model; never touches local data.
/// </summary>
public sealed class ContentProtectionBinder
{
    private readonly AppShellViewModel _shell;
    private readonly Action<bool, string> _apply;
    private WorkspaceViewModel? _workspace;

    /// <summary>Subscribes to <paramref name="shell"/> and applies the current state once.</summary>
    public ContentProtectionBinder(AppShellViewModel shell, Action<bool, string> apply)
    {
        ArgumentNullException.ThrowIfNull(shell);
        ArgumentNullException.ThrowIfNull(apply);
        _shell = shell;
        _apply = apply;
        _shell.PropertyChanged += this.OnShellPropertyChanged;
        this.Attach(_shell.ActiveWorkspace);
        this.Push();
    }

    private void OnShellPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!string.Equals(e.PropertyName, nameof(AppShellViewModel.ActiveWorkspace), StringComparison.Ordinal))
        {
            return;
        }

        this.Attach(_shell.ActiveWorkspace);
        this.Push();
    }

    private void OnRoomPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.Equals(e.PropertyName, nameof(ActiveRoomViewModel.IsActiveRoomSharingBlocked), StringComparison.Ordinal))
        {
            this.Push();
        }
    }

    private void Attach(WorkspaceViewModel? workspace)
    {
        if (ReferenceEquals(_workspace, workspace))
        {
            return;
        }

        _workspace?.Room.PropertyChanged -= this.OnRoomPropertyChanged;
        _workspace = workspace;
        workspace?.Room.PropertyChanged += this.OnRoomPropertyChanged;
    }

    private void Push() => _apply(_workspace?.Room.IsActiveRoomSharingBlocked == true, _shell.L.SharingBlockedCoverText);
}
