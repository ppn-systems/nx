// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.ViewModels.Abstractions;

namespace Nx.UI.ViewModels.Workspace.Rooms.RoomSettings;

/// <summary>
/// Keeps timed room mutes honest: one timer armed at the earliest expiry (never per room, never polling) and a
/// merge of preference changes made on another device.
/// </summary>
public sealed class RoomMuteCoordinator : IDisposable
{
    private static readonly TimeSpan s_maxDelay = TimeSpan.FromHours(24);

    private readonly IRoomPreferenceWorkspaceSession _session;
    private readonly IRoomMuteStore _store;
    private readonly TimeProvider _time;
    private readonly Action<Action> _post;
    private readonly Action _onChanged;
    private readonly DeadlineTimer _timer;
    private DateTimeOffset? _endDayStart;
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
        _timer = new DeadlineTimer(_time, _post, this.NextDeadline, this.Expire, s_maxDelay);
        _session.RoomPreferencesChanged += this.OnPreferencesChanged;
    }

    /// <summary>
    /// Cancels the previous timer and arms one for the earliest future expiry, if any, or for the start of the day it
    /// falls on: from then the text of a mute no longer names the day.
    /// </summary>
    public void Rearm() => _timer.Rearm();

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        _session.RoomPreferencesChanged -= this.OnPreferencesChanged;
        _timer.Dispose();
    }

    // Only an end less than a day away: every mute the app offers is, and the timer never sleeps longer.
    private DateTimeOffset? NextDeadline()
    {
        DateTimeOffset? end = _store.NextMuteExpiry();
        DateTimeOffset now = _time.GetUtcNow();
        if (end is not { } at || at - now >= s_maxDelay)
        {
            return end;
        }

        TimeZoneInfo zone = _time.LocalTimeZone;
        DateTime day = TimeZoneInfo.ConvertTime(at, zone).Date;
        DateTimeOffset dayStart = new(day, zone.GetUtcOffset(day));
        if (dayStart <= now)
        {
            return end;
        }

        _endDayStart = dayStart;
        return dayStart;
    }

    private void Expire()
    {
        if (_disposed)
        {
            return;
        }

        DateTimeOffset now = _time.GetUtcNow();
        bool newDay = _endDayStart <= now;
        if (newDay)
        {
            _endDayStart = null;
        }

        if (_store.ExpireMutes(now) || newDay)
        {
            _onChanged();
        }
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
