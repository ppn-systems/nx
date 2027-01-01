// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.UI.Core.Platform.Abstractions;

namespace Nx.UI.Tests.Fixtures.Fakes;

internal sealed class FakeDesktopNotifier : IDesktopNotifier
{
    public List<FakeDesktopNotification> Created { get; } = [];

    public event Action<IDesktopNotification>? Activated;

    public IDesktopNotification Create()
    {
        FakeDesktopNotification notification = new();
        this.Created.Add(notification);
        return notification;
    }

    public void Click(IDesktopNotification notification) => this.Activated?.Invoke(notification);
}

internal sealed class FakeDesktopNotification : IDesktopNotification
{
    public List<(string Title, string Text)> Shown { get; } = [];

    public int Closed { get; private set; }

    public void Show(string title, string text) => this.Shown.Add((title, text));

    public void Close() => this.Closed++;
}
