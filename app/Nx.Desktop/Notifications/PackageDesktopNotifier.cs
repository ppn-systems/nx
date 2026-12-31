// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Xml;
using Avalonia.Labs.Notifications;
using Avalonia.Logging;
using Nx.UI.Core.Platform.Abstractions;

namespace Nx.Desktop.Notifications;

/// <summary><see cref="IDesktopNotifier"/> over the notifications of Windows and macOS.</summary>
internal sealed class PackageDesktopNotifier : IDesktopNotifier
{
    private readonly INativeNotificationManager _manager;
    private readonly ConcurrentDictionary<uint, Notification> _shown = new();

    // The package numbers from 1 in every process; this tells a notification of an earlier run apart. It names nothing.
    private readonly string _run = Guid.NewGuid().ToString("N");

    public PackageDesktopNotifier(INativeNotificationManager manager)
    {
        _manager = manager;
        manager.NotificationCompleted += (_, e) =>
        {
            if (e.IsActivated
                && string.Equals(e.NotificationTag, _run, StringComparison.Ordinal)
                && e.NotificationId is { } id
                && _shown.TryGetValue(id, out Notification? notification))
            {
                this.Activated?.Invoke(notification);
            }
        };
    }

    public event Action<IDesktopNotification>? Activated;

    public IDesktopNotification Create() => new Notification(this);

    // Windows takes a notification as XML and refuses all of it for one character XML has no place for.
    internal static string Showable(string text)
    {
        StringBuilder? clean = null;
        for (int i = 0; i < text.Length; i++)
        {
            if (i + 1 < text.Length && XmlConvert.IsXmlSurrogatePair(text[i + 1], text[i]))
            {
                i++;
            }
            else if (!XmlConvert.IsXmlChar(text[i]))
            {
                clean ??= new StringBuilder(text);
                clean[i] = ' ';
            }
        }

        return clean?.ToString() ?? text;
    }

    // No id and no text: the type of the failure is all that is written.
    private static void LogFailure(Exception failure)
        => Logger.TryGet(LogEventLevel.Warning, "Notifications")?.Log(null, "A notification failed: {Failure}", failure.GetType().Name);

    private sealed class Notification(PackageDesktopNotifier owner) : IDesktopNotification
    {
        private INativeNotification? _native;

        [SuppressMessage("Design", "CA1031", Justification = "A notification the system refuses must not stop the message that raised it; it is logged.")]
        public void Show(string title, string text)
        {
            try
            {
                _native ??= owner._manager.CreateNotification(null);
                if (_native is null)
                {
                    return;
                }

                _native.Tag = owner._run;
                _native.Title = Showable(title);
                _native.Message = Showable(text);
                owner._shown[_native.Id] = this;
                _native.Show();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                LogFailure(ex);
            }
        }

        [SuppressMessage("Design", "CA1031", Justification = "Removing a notification is best effort; it is logged.")]
        public void Close()
        {
            try
            {
                _native?.Close();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                LogFailure(ex);
            }
        }
    }
}
