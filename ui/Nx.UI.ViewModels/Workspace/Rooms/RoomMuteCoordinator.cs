// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Abstractions;

namespace Nx.UI.ViewModels.Workspace.Rooms;

/// <summary>
/// Keeps timed room mutes honest: one timer armed at the earliest expiry (never per room, never polling) and a
/// merge of preference changes made on another device.
/// </summary>
public sealed class RoomMuteCoordinator : IDisposable
{
    private static readonly TimeSpan s_minDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan s_maxDelay = TimeSpan.FromHours(24);

    private readonly IRoomPreferenceWorkspaceSession _session;
    private readonly IRoomMuteStore _store;
    private readonly TimeProvider _time;
    private readonly Action<Action> _post;
    private readonly Action _onChanged;
    private CancellationTokenSource? _timer;
    private bool _disposed;

    /// <summary>Creates the coordinator; <paramref name="post"/> marshals work to the UI thread.</summary>
    public RoomMuteCoordinator(
        IRoomPreferenceWorkspaceSession session,
        IRoomMuteStore store,
        TimeProvider time,
        Action<Action> post,
        Action onChanged)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(post);
        ArgumentNullException.ThrowIfNull(onChanged);
        _session = session;
        _store = store;
        _time = time;
        _post = post;
        _onChanged = onChanged;
        _session.RoomPreferencesChanged += this.OnPreferencesChanged;
    }

    /// <summary>Cancels the previous timer and arms one for the earliest future expiry, if any.</summary>
    public void Rearm()
    {
        _timer?.Cancel();
        _timer?.Dispose();
        _timer = null;
        if (_disposed || _store.NextMuteExpiry(_time.GetUtcNow()) is not { } next)
        {
            return;
        }

        TimeSpan delay = next - _time.GetUtcNow();
        delay = delay < s_minDelay ? s_minDelay : (delay > s_maxDelay ? s_maxDelay : delay);
        CancellationTokenSource source = new();
        _timer = source;
        _ = this.WaitAsync(delay, source.Token);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        _session.RoomPreferencesChanged -= this.OnPreferencesChanged;
        _timer?.Cancel();
        _timer?.Dispose();
        _timer = null;
    }

    private async Task WaitAsync(TimeSpan delay, CancellationToken token)
    {
        try
        {
            await Task.Delay(delay, _time, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        _post(() =>
        {
            if (token.IsCancellationRequested)
            {
                return;
            }

            if (_store.ExpireMutes(_time.GetUtcNow()))
            {
                _onChanged();
            }

            this.Rearm();
        });
    }

    private void OnPreferencesChanged(IReadOnlyList<ConversationRoomItem> fresh)
        => _post(() =>
        {
            if (_store.ApplyPreferences(fresh))
            {
                _onChanged();
            }

            this.Rearm();
        });
}
