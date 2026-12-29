// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace.Omnichannel;

/// <summary>
/// The reply window of the open room: whether a reply to the customer is still accepted and how long is left. It changes by
/// itself when the deadline passes, without a new event from the server.
/// </summary>
public sealed class ReplyWindowViewModel : ObservableObject, IDisposable
{
    private readonly IUIDispatcher _dispatcher;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private ConversationRoomItem? _room;
    private ITimer? _timer;
    private bool _disposed;

    internal ReplyWindowViewModel(IUIDispatcher dispatcher, LocalizationService loc, TimeProvider time)
    {
        _dispatcher = dispatcher;
        _loc = loc;
        _time = time;
    }

    /// <summary>True when the open conversation no longer accepts a reply to the customer.</summary>
    public bool IsClosed => _room?.IsReplyWindowClosed(_time.GetUtcNow()) ?? false;

    /// <summary>Whether the platform will no longer accept a reply at <paramref name="instant"/>.</summary>
    internal bool IsClosedAt(DateTimeOffset instant) => _room?.IsReplyWindowClosed(instant) ?? false;

    /// <summary>Time left to reply, in whole minutes rounded up; empty when there is no window or it is closed.</summary>
    public string TimeLeftText
    {
        get
        {
            TimeSpan left = this.TimeLeft;
            if (left <= TimeSpan.Zero)
            {
                return string.Empty;
            }

            long minutes = (long)Math.Ceiling(left.TotalMinutes);
            return minutes < 60
                ? _loc.Format("ReplyWindowTimeLeftMinutesFormat", minutes)
                : _loc.Format("ReplyWindowTimeLeftHoursFormat", minutes / 60, minutes % 60);
        }
    }

    /// <summary>True when <see cref="TimeLeftText"/> is shown.</summary>
    public bool HasTimeLeft => this.TimeLeft > TimeSpan.Zero;

    private TimeSpan TimeLeft
        => _room?.ReplyDeadlineUtc is DateTimeOffset deadline && !this.IsClosed ? deadline - _time.GetUtcNow() : TimeSpan.Zero;

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        _timer?.Dispose();
        _timer = null;
    }

    /// <summary>Follows <paramref name="room"/>, on open and on every change pushed for it.</summary>
    internal void Show(ConversationRoomItem room)
    {
        _room = room;
        this.Refresh();
    }

    /// <summary>No conversation is open: there is no window to count down.</summary>
    internal void Clear()
    {
        _room = null;
        this.Refresh();
    }

    /// <summary>Raises every property again and arms the timer for the next change of the text or of the state.</summary>
    internal void Refresh()
    {
        if (_disposed)
        {
            return;
        }

        this.ArmTimer();
        this.OnPropertyChanged(nameof(this.IsClosed));
        this.OnPropertyChanged(nameof(this.TimeLeftText));
        this.OnPropertyChanged(nameof(this.HasTimeLeft));
    }

    private void ArmTimer()
    {
        TimeSpan left = this.TimeLeft;
        if (left <= TimeSpan.Zero)
        {
            _timer?.Dispose();
            _timer = null;
            return;
        }

        // The text counts whole minutes, so it next changes when the started minute is used up; the last change is the deadline.
        TimeSpan due = TimeSpan.FromTicks(((left.Ticks - 1) % TimeSpan.TicksPerMinute) + 1);
        _timer ??= _time.CreateTimer(_ => _dispatcher.Post(this.Refresh), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _ = _timer.Change(due, Timeout.InfiniteTimeSpan);
    }
}
