// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.UI.Core.Localization;
using Nx.UI.ViewModels.Settings;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.ViewModels.Shell;

/// <summary>Decides which shell events show a toast, what it says and which conversation it opens.</summary>
/// <remarks>Public so the test assembly can reach it without <c>InternalsVisibleTo</c>; not part of the app's API surface.</remarks>
public sealed class ShellToastRouter
{
    private readonly Func<bool>? _isInFront;
    private readonly DesktopAlerts? _alerts;
    private readonly NotificationToastViewModel _toast;
    private readonly LocalizationService _loc;
    private readonly SettingsViewModel _settings;
    private readonly Func<WorkspaceViewModel?> _active;
    private readonly Func<bool> _isLocked;

    /// <summary>Initializes a new <see cref="ShellToastRouter"/>.</summary>
    /// <param name="toast">The toast banner.</param>
    /// <param name="localization">Localized toast texts.</param>
    /// <param name="settings">Notification preferences.</param>
    /// <param name="active">Returns the active workspace.</param>
    /// <param name="isLocked">True while the workspace is locked.</param>
    public ShellToastRouter(
        NotificationToastViewModel toast,
        LocalizationService localization,
        SettingsViewModel settings,
        Func<WorkspaceViewModel?> active,
        Func<bool> isLocked)
        : this(toast, localization, settings, active, isLocked, isInFront: null, alerts: null)
    {
    }

    internal ShellToastRouter(
        NotificationToastViewModel toast,
        LocalizationService localization,
        SettingsViewModel settings,
        Func<WorkspaceViewModel?> active,
        Func<bool> isLocked,
        Func<bool>? isInFront,
        DesktopAlerts? alerts)
    {
        ArgumentNullException.ThrowIfNull(toast);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(active);
        ArgumentNullException.ThrowIfNull(isLocked);

        _toast = toast;
        _loc = localization;
        _settings = settings;
        _active = active;
        _isLocked = isLocked;
        _isInFront = isInFront;
        _alerts = alerts;
    }

    /// <summary>
    /// Announces a message of a scope, unless the member is reading it or notifications are off: with the operating
    /// system's notification while the app is not in front and the platform has one, else with the toast.
    /// </summary>
    /// <param name="scopeKey">The scope that received it.</param>
    /// <param name="roomId">The room.</param>
    /// <param name="roomTitle">The room title.</param>
    /// <param name="senderName">The sender.</param>
    public void NotifyIncomingMessage(string scopeKey, Guid roomId, string roomTitle, string senderName)
    {
        if (!_settings.EnableNotifications)
        {
            return;
        }

        // Never both. The lock does not stop the operating system's notification, which names nothing.
        if (_alerts is not null && _isInFront?.Invoke() == false)
        {
            _alerts.Notify(scopeKey, roomId);
            return;
        }

        if (_isLocked())
        {
            return;
        }

        WorkspaceViewModel? active = _active();
        bool viewingActiveRoomBottom = active is not null
            && string.Equals(active.Account.ScopeKey, scopeKey, StringComparison.Ordinal)
            && active.MessageTimeline.ReadMarker.IsSeen(roomId);

        if (viewingActiveRoomBottom)
        {
            return;
        }

        this.ShowMessageToast(scopeKey, roomId, roomTitle, senderName);
    }

    /// <summary>Shows the sample notification of the Settings screen.</summary>
    public void ShowTestNotification()
    {
        if (!_settings.EnableNotifications)
        {
            return;
        }

        WorkspaceViewModel? active = _active();
        string roomTitle = active?.Room.ActiveRoomTitle ?? active?.Account.OrganizationName ?? string.Empty;
        if (string.IsNullOrWhiteSpace(roomTitle))
        {
            roomTitle = "PPN Systems";
        }

        this.ShowMessageToast(
            active?.Account.ScopeKey ?? string.Empty,
            active?.Room.ActiveRoomId ?? Guid.Empty,
            roomTitle,
            _loc.Get("ToastTestSenderName"));
    }

    /// <summary>Says that a screenshot was attached.</summary>
    /// <param name="fileName">The file name of the screenshot.</param>
    public void ShowCaptureSaved(string fileName)
    {
        WorkspaceViewModel? active = _active();
        _toast.Show(
            active?.Account.ScopeKey ?? string.Empty,
            active?.Room.ActiveRoomId ?? Guid.Empty,
            _loc.Get("ToastCaptureSavedTitle"),
            _loc.Format("ToastCaptureSavedSubtitleFormat", fileName),
            playSound: false);
    }

    /// <summary>Says that a picked file was rejected.</summary>
    /// <param name="message">The localized reason.</param>
    public void ShowFileRejected(string message)
        => _toast.Show(_active()?.Account.ScopeKey ?? string.Empty, Guid.Empty, _loc.Get("AttachmentRejectedTitle"), message, playSound: false);

    /// <summary>Says that something failed; clicking the toast does nothing.</summary>
    /// <param name="titleKey">Resource key of the title.</param>
    /// <param name="subtitleKey">Resource key of the explanation.</param>
    public void ShowFailure(string titleKey, string subtitleKey)
        => _toast.ShowNotice(_loc.Get(titleKey), _loc.Get(subtitleKey));

    private void ShowMessageToast(string scopeKey, Guid roomId, string roomTitle, string senderName)
        => _toast.Show(
            scopeKey,
            roomId,
            _loc.Format("ToastNewMessageTitleFormat", senderName),
            _loc.Format("ToastNewMessageSubtitleFormat", roomTitle),
            playSound: _settings.EnableNotificationSound);
}
