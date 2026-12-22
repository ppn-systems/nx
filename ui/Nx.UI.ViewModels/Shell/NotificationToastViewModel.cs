// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Abstractions;

namespace Nx.UI.ViewModels.Shell;

/// <summary>In-app notification toast banner: its text, visibility and the conversation it opens.</summary>
public sealed partial class NotificationToastViewModel : ObservableObject
{
    private readonly INotificationService _notificationService;
    private readonly Func<string, bool> _activateScopeIfKnown;
    private readonly Func<Guid, Task> _selectRoomInActiveWorkspace;
    private readonly Action _closeSettings;
    private string _targetScopeKey = string.Empty;
    private Guid _targetRoomId;
    private bool _inert;

    /// <summary>Initializes a new <see cref="NotificationToastViewModel"/>.</summary>
    /// <param name="notificationService">Plays the notification sound.</param>
    /// <param name="activateScopeIfKnown">Activates the scope with the given key and returns <see langword="true"/> when it is attached.</param>
    /// <param name="selectRoomInActiveWorkspace">Selects a room in the active workspace, if any.</param>
    /// <param name="closeSettings">Closes the Settings modal.</param>
    public NotificationToastViewModel(
        INotificationService notificationService,
        Func<string, bool> activateScopeIfKnown,
        Func<Guid, Task> selectRoomInActiveWorkspace,
        Action closeSettings)
    {
        ArgumentNullException.ThrowIfNull(notificationService);
        ArgumentNullException.ThrowIfNull(activateScopeIfKnown);
        ArgumentNullException.ThrowIfNull(selectRoomInActiveWorkspace);
        ArgumentNullException.ThrowIfNull(closeSettings);

        _notificationService = notificationService;
        _activateScopeIfKnown = activateScopeIfKnown;
        _selectRoomInActiveWorkspace = selectRoomInActiveWorkspace;
        _closeSettings = closeSettings;
    }

    /// <summary>True when the in-app notification toast banner is visible.</summary>
    [ObservableProperty]
    public partial bool IsVisible { get; set; }

    /// <summary>Title displayed in the active in-app toast banner.</summary>
    [ObservableProperty]
    public partial string Title { get; set; } = string.Empty;

    /// <summary>Subtitle displayed in the active in-app toast banner.</summary>
    [ObservableProperty]
    public partial string Subtitle { get; set; } = string.Empty;

    /// <summary>Shows the toast and remembers the conversation it opens.</summary>
    /// <param name="scopeKey">Scope that owns the conversation, or empty.</param>
    /// <param name="roomId">Room to open, or <see cref="Guid.Empty"/>.</param>
    /// <param name="title">Toast title.</param>
    /// <param name="subtitle">Toast subtitle.</param>
    /// <param name="playSound">Whether to play the notification sound.</param>
    public void Show(string scopeKey, Guid roomId, string title, string subtitle, bool playSound)
    {
        _inert = false;
        _targetScopeKey = scopeKey;
        _targetRoomId = roomId;
        this.Title = title;
        this.Subtitle = subtitle;
        this.IsVisible = true;

        if (playSound)
        {
            _notificationService.PlayNotificationSound();
        }
    }

    /// <summary>Shows a notice that only informs: clicking it does nothing, the close button removes it.</summary>
    /// <param name="title">Toast title.</param>
    /// <param name="subtitle">Toast subtitle.</param>
    public void ShowNotice(string title, string subtitle)
    {
        this.Show(string.Empty, Guid.Empty, title, subtitle, playSound: false);
        _inert = true;
    }

    /// <summary>Dismisses the active in-app notification toast.</summary>
    [RelayCommand]
    public void Dismiss() => this.IsVisible = false;

    /// <summary>Opens the conversation referenced by the active notification toast.</summary>
    [RelayCommand]
    public async Task OpenAsync()
    {
        if (_inert)
        {
            return;
        }

        this.IsVisible = false;
        _closeSettings();

        if (!string.IsNullOrEmpty(_targetScopeKey))
        {
            _ = _activateScopeIfKnown(_targetScopeKey);
        }

        if (_targetRoomId != Guid.Empty)
        {
            await _selectRoomInActiveWorkspace(_targetRoomId).ConfigureAwait(true);
        }
    }
}
