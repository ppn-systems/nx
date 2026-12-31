// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.ViewModels.Shell.Notifications;

namespace Nx.Shell.Push;

/// <summary>
/// What a platform head calls when a notification was tapped. It keeps the newest target until the shell connects, then
/// delivers each one on the UI thread. The values are untrusted and are never logged.
/// </summary>
public sealed class PushTapRelay
{
    private readonly Lock _gate = new();
    private IUIDispatcher? _dispatcher;
    private Action<PushTarget>? _open;
    private PushTarget? _kept;

    /// <summary>The relay of the process, which the heads and the shell share.</summary>
    public static PushTapRelay Shared { get; } = new();

    /// <summary>Takes every string value of a tapped notification; values that name no target are ignored.</summary>
    /// <param name="values">The data of the notification, as the system handed it to the app.</param>
    public void Submit(IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(values);

        if (PushTarget.Parse(key => values.TryGetValue(key, out string? value) ? value : null) is not { } target)
        {
            return;
        }

        lock (_gate)
        {
            if (_open is null)
            {
                _kept = target;
                return;
            }

            this.Deliver(target);
        }
    }

    /// <summary>Connects the shell; a target that arrived before is delivered now.</summary>
    /// <param name="dispatcher">Moves a target to the UI thread.</param>
    /// <param name="open">Opens a target.</param>
    public void Connect(IUIDispatcher dispatcher, Action<PushTarget> open)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(open);

        lock (_gate)
        {
            _dispatcher = dispatcher;
            _open = open;
            if (_kept is { } kept)
            {
                _kept = null;
                this.Deliver(kept);
            }
        }
    }

    private void Deliver(PushTarget target)
    {
        Action<PushTarget> open = _open!;
        _dispatcher!.Post(() => open(target));
    }
}
