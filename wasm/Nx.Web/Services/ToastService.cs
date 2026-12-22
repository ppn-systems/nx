// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Nx.Web.Services;

/// <summary>
/// Visual kind of a toast; maps to the <c>toast--*</c> CSS classes.
/// </summary>
internal enum ToastKind
{
    Success,
    Error,
    Info,
}

/// <summary>
/// One transient message. <see cref="Key"/> is a localization key resolved by <c>ToastHost</c>.
/// </summary>
internal sealed record ToastMessage(Guid Id, ToastKind Kind, string Key);

/// <summary>
/// Holds the transient messages shown by <c>ToastHost</c>. Messages dismiss themselves after <see cref="Lifetime"/>.
/// </summary>
internal sealed class ToastService
{
    /// <summary>How long a toast stays on screen.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(5);

    private readonly TimeProvider _time;
    private readonly List<ToastMessage> _items = [];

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
    public void Show(ToastKind kind, string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ToastMessage message = new(Guid.NewGuid(), kind, key);
        _items.Add(message);
        this.Changed?.Invoke();
        _ = this.DismissLaterAsync(message.Id);
    }

    /// <summary>Removes a toast immediately.</summary>
    public void Dismiss(Guid id)
    {
        if (_items.RemoveAll(m => m.Id == id) > 0)
        {
            this.Changed?.Invoke();
        }
    }

    private async Task DismissLaterAsync(Guid id)
    {
        await Task.Delay(Lifetime, _time).ConfigureAwait(false);
        this.Dismiss(id);
    }
}
