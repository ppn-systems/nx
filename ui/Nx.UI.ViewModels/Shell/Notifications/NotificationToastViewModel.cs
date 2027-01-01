// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Platform.Abstractions;

namespace Nx.UI.ViewModels.Shell.Notifications;

/// <summary>In-app notification toast banner: its text, visibility and the conversation it opens.</summary>
public sealed partial class NotificationToastViewModel : ObservableObject
{
    private readonly INotificationSoundPlayer _notificationService;
    private readonly Func<string, bool> _activateScopeIfKnown;
    private readonly Func<Guid, Task> _selectRoomInActiveWorkspace;
    private readonly Action _closeSettings;
    private string _targetScopeKey = string.Empty;
    private Guid _targetRoomId;
    private Func<Task>? _targetOpen;
    private bool _inert;
    private StandingNotice? _standing;

    /// <summary>Initializes a new <see cref="NotificationToastViewModel"/>.</summary>
    /// <param name="notificationService">Plays the notification sound.</param>
    /// <param name="activateScopeIfKnown">Activates the scope with the given key and returns <see langword="true"/> when it is attached.</param>
    /// <param name="selectRoomInActiveWorkspace">Selects a room in the active workspace, if any.</param>
    /// <param name="closeSettings">Closes the Settings dialog.</param>
    public NotificationToastViewModel(
        INotificationSoundPlayer notificationService,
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
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial string Title { get; set; } = string.Empty;

    /// <summary>Subtitle displayed in the active in-app toast banner.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial string Subtitle { get; set; } = string.Empty;

    /// <summary>What a screen reader says for the toast: its title and subtitle.</summary>
    public string AccessibleName => this.Title + ". " + this.Subtitle;

    /// <summary>True while the toast shows the standing notice, whose text is wrapped and never cut.</summary>
    [ObservableProperty]
    public partial bool IsStandingNotice { get; private set; }

    /// <summary>Shows the toast and remembers the conversation it opens. A pinned notice comes back when it is closed.</summary>
    /// <param name="scopeKey">Scope that owns the conversation, or empty.</param>
    /// <param name="roomId">Room to open, or <see cref="Guid.Empty"/>.</param>
    /// <param name="title">Toast title.</param>
    /// <param name="subtitle">Toast subtitle.</param>
    /// <param name="playSound">Whether to play the notification sound.</param>
    /// <param name="open">Opens what no room stands for, after the scope is active.</param>
    public void Show(string scopeKey, Guid roomId, string title, string subtitle, bool playSound, Func<Task>? open = null)
    {
        // A notice that is not pinned gives way for good.
        if (_standing is { IsPinned: false } replaced)
        {
            _standing = null;
            replaced.Closed();
        }

        this.IsStandingNotice = false;
        _inert = false;
        _targetScopeKey = scopeKey;
        _targetRoomId = roomId;
        _targetOpen = open;
        this.Title = title;
        this.Subtitle = subtitle;
        this.IsVisible = true;

        if (playSound)
        {
            _notificationService.PlayNotificationSound();
        }
    }

    /// <summary>
    /// Shows the toast of something that arrived by itself. While a pinned notice is on screen it only sounds: the notice
    /// stays until the user closes it or acts on it.
    /// </summary>
    /// <param name="scopeKey">Scope that owns the conversation.</param>
    /// <param name="roomId">Room to open.</param>
    /// <param name="title">Toast title.</param>
    /// <param name="subtitle">Toast subtitle.</param>
    /// <param name="playSound">Whether to play the notification sound.</param>
    /// <param name="open">Opens what no room stands for, after the scope is active.</param>
    public void ShowArrival(string scopeKey, Guid roomId, string title, string subtitle, bool playSound, Func<Task>? open = null)
    {
        if (!this.IsStandingNotice || _standing is not { IsPinned: true })
        {
            this.Show(scopeKey, roomId, title, subtitle, playSound, open);
        }
        else if (playSound)
        {
            _notificationService.PlayNotificationSound();
        }
    }

    /// <summary>Shows the standing notice; it replaces an earlier one.</summary>
    /// <param name="title">Toast title.</param>
    /// <param name="subtitle">Toast subtitle.</param>
    /// <param name="isPinned">Whether it stays until the user closes it or acts on it.</param>
    /// <param name="open">Invoked when the user clicks it.</param>
    /// <param name="closed">Invoked when it is gone without having been clicked.</param>
    internal void ShowStanding(string title, string subtitle, bool isPinned, Action open, Action closed)
    {
        _standing = new StandingNotice(title, subtitle, isPinned, open, closed);
        this.PresentStanding(_standing);
    }

    /// <summary>Words the standing notice anew, without bringing it over a toast that covers it.</summary>
    /// <param name="title">Toast title.</param>
    /// <param name="subtitle">Toast subtitle.</param>
    internal void RewordStanding(string title, string subtitle)
    {
        if (_standing is null)
        {
            return;
        }

        _standing = _standing with { Title = title, Subtitle = subtitle };
        if (this.IsStandingNotice)
        {
            this.PresentStanding(_standing);
        }
    }

    /// <summary>Hides whatever toast is up, but never the standing notice, which only its user takes away.</summary>
    internal void HideAllButStanding()
    {
        if (!this.IsStandingNotice)
        {
            this.IsVisible = false;
            this.RestoreStanding();
        }
    }

    /// <summary>Takes the standing notice away, if there is one.</summary>
    internal void WithdrawStanding()
    {
        _standing = null;
        if (this.IsStandingNotice)
        {
            this.IsStandingNotice = false;
            this.IsVisible = false;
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
    public void Dismiss()
    {
        if (this.IsStandingNotice)
        {
            StandingNotice? closed = _standing;
            this.WithdrawStanding();
            closed?.Closed();
            return;
        }

        this.IsVisible = false;
        this.RestoreStanding();
    }

    /// <summary>Opens the conversation referenced by the active notification toast.</summary>
    [RelayCommand]
    public async Task OpenAsync()
    {
        if (this.IsStandingNotice && _standing is { } standing)
        {
            this.WithdrawStanding();
            _closeSettings();
            standing.Open();
            return;
        }

        if (_inert)
        {
            return;
        }

        // Taken before a pinned notice comes back over it.
        Guid roomId = _targetRoomId;
        Func<Task>? open = _targetOpen;
        string scopeKey = _targetScopeKey;
        this.IsVisible = false;
        this.RestoreStanding();
        _closeSettings();

        if (!string.IsNullOrEmpty(scopeKey))
        {
            _ = _activateScopeIfKnown(scopeKey);
        }

        if (open is not null)
        {
            await open().ConfigureAwait(true);
        }
        else if (roomId != Guid.Empty)
        {
            await _selectRoomInActiveWorkspace(roomId).ConfigureAwait(true);
        }
    }

    private void RestoreStanding()
    {
        if (_standing is { } standing)
        {
            this.PresentStanding(standing);
        }
    }

    private void PresentStanding(StandingNotice notice)
    {
        _inert = false;
        _targetScopeKey = string.Empty;
        _targetRoomId = Guid.Empty;
        _targetOpen = null;
        this.Title = notice.Title;
        this.Subtitle = notice.Subtitle;
        this.IsStandingNotice = true;
        this.IsVisible = true;
    }

    private sealed record StandingNotice(string Title, string Subtitle, bool IsPinned, Action Open, Action Closed);
}
