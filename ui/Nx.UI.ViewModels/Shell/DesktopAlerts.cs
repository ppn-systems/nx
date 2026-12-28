// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Branding;
using Nx.UI.Core.Localization;

namespace Nx.UI.ViewModels.Shell;

/// <summary>
/// The operating system's notifications of incoming messages: a fixed title and text that name nothing. Which account
/// and room a notification stands for is kept here, in memory only.
/// </summary>
internal sealed class DesktopAlerts
{
    private static string Title => ClientBrand.DisplayName;
    private static readonly TimeSpan s_limit = TimeSpan.FromMinutes(1);

    private readonly IDesktopNotifier _notifier;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly Func<string, Guid, AlertSubject?> _describe;
    private readonly Dictionary<(string ScopeKey, Guid RoomId, bool IsReminder), Alert> _alerts = [];

    /// <summary>Initializes a new <see cref="DesktopAlerts"/>.</summary>
    /// <param name="notifier">The platform's notifications.</param>
    /// <param name="localization">Localized texts.</param>
    /// <param name="time">The clock of the limit of one a minute.</param>
    /// <param name="dispatcher">Moves a click to the UI thread.</param>
    /// <param name="describe">What a room of a scope is, or <see langword="null"/> when the scope is not attached.</param>
    /// <param name="open">Invoked on the UI thread with what a clicked notification stands for.</param>
    public DesktopAlerts(
        IDesktopNotifier notifier,
        LocalizationService localization,
        TimeProvider time,
        IUIDispatcher dispatcher,
        Func<string, Guid, AlertSubject?> describe,
        Action<PushTarget> open)
    {
        _notifier = notifier;
        _loc = localization;
        _time = time;
        _describe = describe;
        notifier.Activated += clicked => dispatcher.Post(() =>
        {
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

    /// <summary>Raises the notification of a conversation, at most once a minute for each.</summary>
    /// <param name="scopeKey">The scope that received the message.</param>
    /// <param name="roomId">The room.</param>
    public void Notify(string scopeKey, Guid roomId)
    {
        if (this.AlertOf(scopeKey, roomId, isReminder: false) is not var (alert, subject))
        {
            return;
        }

        if (_time.GetUtcNow() - alert.ShownAt < s_limit)
        {
            return;
        }

        this.Show(alert, subject.IsCustomer ? "DesktopCustomerMessageText" : "DesktopNewMessageText");
    }

    /// <summary>
    /// Raises the notification that a reminder's time came. It is one of its own beside the conversation's, so that
    /// neither replaces the other, and the limit of one a minute does not apply.
    /// </summary>
    /// <param name="scopeKey">The scope that received it.</param>
    /// <param name="roomId">The room.</param>
    public void NotifyDueReminder(string scopeKey, Guid roomId)
    {
        if (this.AlertOf(scopeKey, roomId, isReminder: true) is var (alert, _))
        {
            this.Show(alert, "ToastReminderDueTitle");
        }
    }

    private (Alert Alert, AlertSubject Subject)? AlertOf(string scopeKey, Guid roomId, bool isReminder)
    {
        if (_describe(scopeKey, roomId) is not { } subject)
        {
            return null;
        }

        if (!_alerts.TryGetValue((scopeKey, roomId, isReminder), out Alert? alert))
        {
            alert = new Alert(_notifier.Create(), new RoomPushTarget(subject.OrganizationId, roomId));
            _alerts.Add((scopeKey, roomId, isReminder), alert);
        }

        return (alert, subject);
    }

    private void Show(Alert alert, string textKey)
    {
        alert.ShownAt = _time.GetUtcNow();
        alert.Notification.Show(Title, _loc.Get(textKey));
    }

    /// <summary>
    /// Closes what was shown, one by one, and starts the limit again. What each stands for is kept: a click may bring
    /// the app to the front before its activation arrives.
    /// </summary>
    public void Clear()
    {
        foreach (Alert alert in _alerts.Values)
        {
            if (alert.ShownAt is not null)
            {
                alert.ShownAt = null;
                alert.Notification.Close();
            }
        }
    }

    private sealed class Alert(IDesktopNotification notification, PushTarget target)
    {
        public IDesktopNotification Notification { get; } = notification;

        public PushTarget Target { get; } = target;

        public DateTimeOffset? ShownAt { get; set; }
    }
}

/// <summary>What a notification needs to know about a room.</summary>
/// <param name="OrganizationId">The organization of the account that has it.</param>
/// <param name="IsCustomer">Whether it is a conversation with a customer.</param>
internal readonly record struct AlertSubject(Guid OrganizationId, bool IsCustomer);
