// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Web.Services;

/// <summary>
/// One transient message. <see cref="Key"/> is a localization key resolved by <c>ToastHost</c>; an act, when there is a
/// real way back or on, is a button beside it.
/// </summary>
internal sealed record ToastMessage(Guid Id, string Key, ToastAct? Act = null);

/// <summary>The one thing a message offers: its words as a localization key, and what pressing it does.</summary>
internal sealed record ToastAct(string Key, Action Run);

/// <summary>
/// Holds the transient messages shown by <c>ToastHost</c>. Messages dismiss themselves after <see cref="Lifetime"/>, and
/// wait while the reader is on them.
/// </summary>
internal sealed class ToastService
{
    /// <summary>How long a toast stays on screen.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(8);

    private readonly TimeProvider _time;
    private readonly List<ToastMessage> _items = [];
    private readonly Dictionary<Guid, CancellationTokenSource> _clocks = [];

    public ToastService(TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        _time = time;
    }

    /// <summary>Raised whenever the list of visible toasts changes.</summary>
    public event Action? Changed;

    /// <summary>The toasts currently visible, oldest first.</summary>
    public IReadOnlyList<ToastMessage> Items => _items;

    /// <summary>Shows a toast for <see cref="Lifetime"/>. <paramref name="key"/> is a <c>Toast_*</c> resource key.</summary>
    public void Show(string key, ToastAct? act = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ToastMessage message = new(Guid.NewGuid(), key, act);
        _items.Add(message);
        this.Changed?.Invoke();
        this.Resume(message.Id);
    }

    /// <summary>Removes a toast immediately.</summary>
    public void Dismiss(Guid id)
    {
        this.Pause(id);
        if (_items.RemoveAll(m => m.Id == id) > 0)
        {
            this.Changed?.Invoke();
        }
    }

    /// <summary>Stops the clock of a toast, while the pointer or the focus is on it.</summary>
    public void Pause(Guid id)
    {
        if (_clocks.Remove(id, out CancellationTokenSource? clock))
        {
            clock.Cancel();
            clock.Dispose();
        }
    }

    /// <summary>Gives a toast its full time again.</summary>
    public void Resume(Guid id)
    {
        this.Pause(id);
        if (_items.Exists(m => m.Id == id))
        {
            CancellationTokenSource clock = new();
            _clocks[id] = clock;
            _ = this.DismissLaterAsync(id, clock.Token);
        }
    }

    private async Task DismissLaterAsync(Guid id, CancellationToken ct)
    {
        try
        {
            await Task.Delay(Lifetime, _time, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        this.Dismiss(id);
    }
}
