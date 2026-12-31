// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.Core.Platform.Abstractions;

/// <summary>The notifications of the operating system, on a platform that has them.</summary>
public interface IDesktopNotifier
{
    /// <summary>Raised when the member clicks a notification; it may come on any thread.</summary>
    event Action<IDesktopNotification>? Activated;

    /// <summary>Creates a notification that is not shown yet. It carries no id of what it stands for.</summary>
    IDesktopNotification Create();
}

/// <summary>One notification, which can be shown again in place.</summary>
public interface IDesktopNotification
{
    /// <summary>Shows the notification, or shows it again.</summary>
    /// <param name="title">The title.</param>
    /// <param name="text">The text.</param>
    void Show(string title, string text);

    /// <summary>Removes what the platform allows to be removed.</summary>
    void Close();
}
