// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Releases.Branding;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.State;

namespace Nx.UI.ViewModels.Shell.Notifications;

/// <summary>
/// The operating system's notifications of incoming messages: who wrote, and the text when the member wants it shown.
/// They are made on this device from its own connection and are no push. Which account and room a notification stands
/// for is kept here, in memory only.
/// </summary>
internal sealed class DesktopAlerts
{
    private static readonly TimeSpan s_limit = TimeSpan.FromMinutes(1);

    private readonly IDesktopNotifier _notifier;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly Func<string, Guid, AlertSubject?> _describe;
    private IDesktopNotification? _sample;
    private IDesktopNotification? _keepsRunning;
    private readonly Dictionary<(string ScopeKey, Guid RoomId, AlertKind Kind), Alert> _alerts = [];

    /// <summary>Initializes a new <see cref="DesktopAlerts"/>.</summary>
    /// <param name="notifier">The platform's notifications.</param>
    /// <param name="localization">Localized texts.</param>
    /// <param name="time">The clock of the limit of one a minute.</param>
    /// <param name="dispatcher">Moves a click to the UI thread.</param>
    /// <param name="describe">What a room of a scope is, or <see langword="null"/> when the scope is not attached.</param>
    /// <param name="open">Invoked on the UI thread with what a clicked notification stands for.</param>
    /// <param name="bringToFront">Invoked on the UI thread when the note that the app keeps running is clicked.</param>
    public DesktopAlerts(
        IDesktopNotifier notifier,
        LocalizationService localization,
        TimeProvider time,
        IUIDispatcher dispatcher,
        Func<string, Guid, AlertSubject?> describe,
        Action<PushTarget> open,
        Action bringToFront)
    {
        _notifier = notifier;
        _loc = localization;
        _time = time;
        _describe = describe;
        notifier.Activated += clicked => dispatcher.Post(() =>
        {
            if (ReferenceEquals(_keepsRunning, clicked))
            {
                bringToFront();
                return;
            }

            foreach (Alert alert in _alerts.Values)
            {
                if (ReferenceEquals(alert.Notification, clicked))
                {
                    open(alert.Target);
                    return;
                }
            }
        });
    }

    /// <summary>
    /// Raises the notification of a conversation, in place of the one it has. One that says nothing new, the same
    /// sender again without a text, is raised at most once a minute.
    /// </summary>
    /// <param name="scopeKey">The scope that received the message.</param>
    /// <param name="message">The message.</param>
    /// <param name="showsText">Whether the text may be shown.</param>
    public void Notify(string scopeKey, ArrivedMessage message, bool showsText)
    {
        if (this.AlertOf(scopeKey, message.RoomId, AlertKind.Message) is not var (alert, subject))
        {
            return;
        }

        string title = TitleOf(message);
        bool hasText = showsText && !string.IsNullOrWhiteSpace(message.Preview);
        if (!hasText && string.Equals(title, alert.Title, StringComparison.Ordinal) && _time.GetUtcNow() - alert.ShownAt < s_limit)
        {
            return;
        }

        alert.Message = message;
        string hidden = message.IsFriendInvite ? nameof(LocalizationService.DesktopFriendInviteHiddenText)
            : subject.IsCustomer ? nameof(LocalizationService.DesktopCustomerMessageText) : nameof(LocalizationService.DesktopNewMessageText);
        this.Show(alert, title, hasText ? message.Preview : _loc.Get(hidden));
    }

    /// <summary>Closes the notification of a message that left the member's view: recalled, hidden, cleared or its room gone.</summary>
    /// <param name="scopeKey">The scope it was removed from.</param>
    /// <param name="removal">What was removed.</param>
    public void Withdraw(string scopeKey, MessageRemoval removal)
    {
        if (_alerts.TryGetValue((scopeKey, removal.RoomId, AlertKind.Message), out Alert? alert)
            && alert.Message is { } message
            && removal.Covers(message.RoomId, message.MessageId, message.RoomSeq))
        {
            Close(alert);
        }
    }

    /// <summary>Tells that the app is still running after its window was closed; a click brings it back.</summary>
    public void ShowKeepsRunning()
    {
        _keepsRunning ??= _notifier.Create();
        _keepsRunning.Show(_loc.KeepsRunningTitle, _loc.KeepsRunningText);
    }

    /// <summary>Raises a sample; a click on it opens nothing.</summary>
    /// <param name="showsText">Whether it has the text of a message.</param>
    public void ShowSample(bool showsText)
    {
        _sample ??= _notifier.Create();
        _sample.Show(_loc.ToastTestSenderName, _loc.Get(showsText ? nameof(LocalizationService.DesktopSampleMessageText) : nameof(LocalizationService.DesktopNewMessageText)));
    }

    /// <summary>
    /// Raises the notification that a reminder's time came. It is one of its own beside the conversation's, so that
    /// neither replaces the other, and the limit of one a minute does not apply.
    /// </summary>
    /// <param name="scopeKey">The scope that received it.</param>
    /// <param name="roomId">The room.</param>
    /// <param name="roomTitle">The room title.</param>
    public void NotifyDueReminder(string scopeKey, Guid roomId, string roomTitle)
    {
        if (this.AlertOf(scopeKey, roomId, AlertKind.Reminder) is var (alert, _))
        {
            this.Show(alert, NameOrBrand(roomTitle), _loc.ToastReminderDueTitle);
        }
    }

    /// <summary>Raises the notification of a customer task that became due, one of its own like a reminder's.</summary>
    /// <param name="scopeKey">The scope that received it.</param>
    /// <param name="roomId">The customer's conversation, or <see cref="Guid.Empty"/> for a customer without one.</param>
    /// <param name="contactId">The customer.</param>
    /// <param name="customer">The customer's name.</param>
    /// <param name="kind">The kind of task.</param>
    public void NotifyDueTask(string scopeKey, Guid roomId, Guid contactId, string customer, string kind)
    {
        // Each customer without a conversation has a notification of its own.
        (Guid id, AlertKind of) = roomId == Guid.Empty ? (contactId, AlertKind.RecordTask) : (roomId, AlertKind.Task);
        if (this.AlertOf(scopeKey, id, of) is var (alert, _))
        {
            this.Show(alert, NameOrBrand(customer), _loc.Format(nameof(LocalizationService.CareDueTextFormat), _loc.CareDueTitle, kind));
        }
    }

    private (Alert Alert, AlertSubject Subject)? AlertOf(string scopeKey, Guid roomId, AlertKind kind)
    {
        if (_describe(scopeKey, roomId) is not { } subject)
        {
            return null;
        }

        if (!_alerts.TryGetValue((scopeKey, roomId, kind), out Alert? alert))
        {
            // A task names a customer's conversation, which the list may not hold; a tap then asks for it.
            PushTarget target = kind == AlertKind.Task ? new ConversationPushTarget(subject.OrganizationId, roomId)
                : kind == AlertKind.RecordTask ? new CustomerPushTarget(subject.OrganizationId, roomId)
                : new RoomPushTarget(subject.OrganizationId, roomId);
            alert = new Alert(_notifier.Create(), target);
            _alerts.Add((scopeKey, roomId, kind), alert);
        }

        return (alert, subject);
    }

    private static string TitleOf(ArrivedMessage message)
        => message.IsDirect || string.IsNullOrWhiteSpace(message.SenderName) || string.Equals(message.SenderName, message.RoomTitle, StringComparison.Ordinal)
            ? NameOrBrand(message.RoomTitle)
            : string.IsNullOrWhiteSpace(message.RoomTitle) ? message.SenderName : message.SenderName + " · " + message.RoomTitle;

    private static string NameOrBrand(string name) => string.IsNullOrWhiteSpace(name) ? ClientBrand.DisplayName : name;

    private static void Close(Alert alert)
    {
        if (alert.ShownAt is not null)
        {
            alert.ShownAt = null;
            alert.Message = null;
            alert.Notification.Close();
        }
    }

    private void Show(Alert alert, string title, string text)
    {
        alert.ShownAt = _time.GetUtcNow();
        alert.Title = title;
        alert.Notification.Show(title, text);
    }

    /// <summary>
    /// Closes what was shown, one by one, and starts the limit again. What each stands for is kept: a click may bring
    /// the app to the front before its activation arrives.
    /// </summary>
    public void Clear()
    {
        foreach (Alert alert in _alerts.Values)
        {
            Close(alert);
        }
    }

    // What a notification of a conversation stands for; one of a kind never replaces another kind.
    private enum AlertKind
    {
        Message,
        Reminder,
        Task,

        // A task of a customer without a conversation, held by the contact's id.
        RecordTask,
    }

    private sealed class Alert(IDesktopNotification notification, PushTarget target)
    {
        public IDesktopNotification Notification { get; } = notification;

        public PushTarget Target { get; } = target;

        public DateTimeOffset? ShownAt { get; set; }

        public string? Title { get; set; }

        public ArrivedMessage? Message { get; set; }
    }
}

/// <summary>What a notification needs to know about a room.</summary>
/// <param name="OrganizationId">The organization of the account that has it.</param>
/// <param name="IsCustomer">Whether it is a conversation with a customer.</param>
internal readonly record struct AlertSubject(Guid OrganizationId, bool IsCustomer);
