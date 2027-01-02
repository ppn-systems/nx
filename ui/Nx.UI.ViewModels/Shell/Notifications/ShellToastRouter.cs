// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nx.UI.Core.Localization;
using Nx.UI.ViewModels.Settings;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.ViewModels.Shell.Notifications;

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
    /// <param name="message">The message.</param>
    public void NotifyIncomingMessage(string scopeKey, ArrivedMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        // Never both. The lock does not stop the operating system's notification, but keeps the text out of it.
        if (_settings.EnableNotifications && this.Native is { } native)
        {
            native.Notify(scopeKey, message, showsText: _settings.ShowMessageInNotification && !_isLocked());
            return;
        }

        if (this.Announces(scopeKey, message.RoomId))
        {
            _toast.ShowArrival(
                scopeKey,
                message.RoomId,
                _loc.Format(message.IsFriendInvite ? nameof(LocalizationService.ToastFriendInviteTitleFormat) : nameof(LocalizationService.ToastNewMessageTitleFormat), message.SenderName),
                _loc.Format(nameof(LocalizationService.ToastNewMessageSubtitleFormat), message.RoomTitle),
                playSound: _settings.EnableNotificationSound);
        }
    }

    /// <summary>Announces that a reminder's time came, under the same rules as a message and with a text of its own.</summary>
    /// <param name="scopeKey">The scope that received it.</param>
    /// <param name="roomId">The room.</param>
    /// <param name="roomTitle">The room title.</param>
    public void NotifyDueReminder(string scopeKey, Guid roomId, string roomTitle)
    {
        if (_settings.EnableNotifications && this.Native is { } native)
        {
            native.NotifyDueReminder(scopeKey, roomId, roomTitle);
            return;
        }

        if (this.Announces(scopeKey, roomId))
        {
            _toast.ShowArrival(
                scopeKey,
                roomId,
                _loc.ToastReminderDueTitle,
                _loc.Format(nameof(LocalizationService.ToastNewMessageSubtitleFormat), roomTitle),
                playSound: _settings.EnableNotificationSound);
        }
    }

    /// <summary>Announces that a customer task became due, under the same rules as a message.</summary>
    /// <param name="scopeKey">The scope that received it.</param>
    /// <param name="roomId">The customer's conversation, or <see cref="Guid.Empty"/> for a customer without one.</param>
    /// <param name="contactId">The customer.</param>
    /// <param name="customer">The customer's name.</param>
    /// <param name="kind">The kind of task.</param>
    public void NotifyDueTask(string scopeKey, Guid roomId, Guid contactId, string customer, string kind)
    {
        if (_settings.EnableNotifications && this.Native is { } native)
        {
            native.NotifyDueTask(scopeKey, roomId, contactId, customer, kind);
            return;
        }

        // Without a conversation there is no room that could be on screen: the contact stands in, and matches none.
        if (this.Announces(scopeKey, roomId == Guid.Empty ? contactId : roomId))
        {
            _toast.ShowArrival(
                scopeKey,
                roomId,
                _loc.CareDueTitle,
                _loc.Format(nameof(LocalizationService.CareDueTextFormat), customer, kind),
                playSound: _settings.EnableNotificationSound,
                open: roomId != Guid.Empty ? null : () => _active()?.ShowCustomerRecordAsync(contactId) ?? Task.CompletedTask);
        }
    }

    // The operating system's notifications, while they stand in for the toast.
    private DesktopAlerts? Native => _isInFront?.Invoke() == false ? _alerts : null;

    private bool Announces(string scopeKey, Guid roomId)
    {
        if (!_settings.EnableNotifications || _isLocked())
        {
            return false;
        }

        WorkspaceViewModel? active = _active();
        bool viewingActiveRoomBottom = active is not null
            && string.Equals(active.Account.ScopeKey, scopeKey, StringComparison.Ordinal)
            && active.MessageTimeline.ReadMarker.IsSeen(roomId);

        return !viewingActiveRoomBottom;
    }

    /// <summary>
    /// Shows the sample of the Settings screen: the operating system's notification where there is one, so that the
    /// member sees whether the system lets it through, else the toast.
    /// </summary>
    public void ShowTestNotification()
    {
        if (!_settings.EnableNotifications)
        {
            return;
        }

        if (_alerts is not null)
        {
            _alerts.ShowSample(showsText: _settings.ShowMessageInNotification);
            return;
        }

        WorkspaceViewModel? active = _active();
        string roomTitle = active?.Room.ActiveRoomTitle ?? active?.Account.OrganizationName ?? string.Empty;
        if (string.IsNullOrWhiteSpace(roomTitle))
        {
            roomTitle = "PPN Systems";
        }

        _toast.Show(
            active?.Account.ScopeKey ?? string.Empty,
            active?.Room.ActiveRoomId ?? Guid.Empty,
            _loc.Format(nameof(LocalizationService.ToastNewMessageTitleFormat), _loc.ToastTestSenderName),
            _loc.Format(nameof(LocalizationService.ToastNewMessageSubtitleFormat), roomTitle),
            playSound: _settings.EnableNotificationSound);
    }

    /// <summary>Says that a screenshot was attached.</summary>
    /// <param name="fileName">The file name of the screenshot.</param>
    public void ShowCaptureSaved(string fileName)
    {
        WorkspaceViewModel? active = _active();
        _toast.Show(
            active?.Account.ScopeKey ?? string.Empty,
            active?.Room.ActiveRoomId ?? Guid.Empty,
            _loc.ToastCaptureSavedTitle,
            _loc.Format(nameof(LocalizationService.ToastCaptureSavedSubtitleFormat), fileName),
            playSound: false);
    }

    /// <summary>Says that a picked file was rejected.</summary>
    /// <param name="message">The localized reason.</param>
    public void ShowFileRejected(string message)
        => _toast.Show(_active()?.Account.ScopeKey ?? string.Empty, Guid.Empty, _loc.AttachmentRejectedTitle, message, playSound: false);

    /// <summary>Says that something failed; clicking the toast does nothing.</summary>
    /// <param name="titleKey">Resource key of the title.</param>
    /// <param name="subtitleKey">Resource key of the explanation.</param>
    public void ShowFailure(string titleKey, string subtitleKey)
        => _toast.ShowNotice(_loc.Get(titleKey), _loc.Get(subtitleKey));
}
