// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Nx.UI.ViewModels.Common;

/// <summary>
/// When a placeholder stands in for content that is being loaded. A wait shorter than <see cref="ShowDelay"/> never
/// shows it; once shown it stays for <see cref="MinimumShown"/>, so that it never flashes. A failure takes it away at once.
/// </summary>
public sealed partial class LoadingPlaceholder : ObservableObject
{
    /// <summary>How long a load runs before the placeholder shows.</summary>
    public static readonly TimeSpan ShowDelay = TimeSpan.FromMilliseconds(200);

    /// <summary>How long a shown placeholder stays at least, also when the content arrives sooner.</summary>
    public static readonly TimeSpan MinimumShown = TimeSpan.FromMilliseconds(300);

    private readonly TimeProvider _time;
    private readonly Action<Action> _post;
    private ITimer? _timer;
    private long _shownAt;
    private int _turn;
    private bool _closed;

    /// <summary>Creates the timing; <paramref name="post"/> runs an action on the UI thread.</summary>
    public LoadingPlaceholder(TimeProvider time, Action<Action> post)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(post);
        _time = time;
        _post = post;
    }

    /// <summary>True while the placeholder stands where the content will; the content is held back meanwhile.</summary>
    [ObservableProperty]
    public partial bool IsShown { get; private set; }

    /// <summary>A load is running and there is nothing to show of it. Called again, the first wait goes on.</summary>
    public void Begin()
    {
        if (_closed)
        {
            return;
        }

        if (this.IsShown)
        {
            // It was about to leave; what it stood for is missing again.
            this.Cancel();
        }
        else if (_timer is null)
        {
            this.Arm(ShowDelay, this.Show);
        }
    }

    /// <summary>The content is there, or there is none: it shows now, or once the placeholder has had its time.</summary>
    public void End()
    {
        if (!this.IsShown)
        {
            this.Cancel();
            return;
        }

        TimeSpan left = MinimumShown - _time.GetElapsedTime(_shownAt);
        if (left <= TimeSpan.Zero)
        {
            this.Stop();
            return;
        }

        this.Arm(left, this.Stop);
    }

    /// <summary>Takes the placeholder away at once: the load failed, or nobody waits for it any more.</summary>
    public void Stop()
    {
        this.Cancel();
        this.IsShown = false;
    }

    /// <summary>Takes it away for good: whoever would have seen it is gone.</summary>
    public void Close()
    {
        _closed = true;
        this.Stop();
    }

    private void Show()
    {
        this.Cancel();
        _shownAt = _time.GetTimestamp();
        this.IsShown = true;
    }

    private void Arm(TimeSpan delay, Action due)
    {
        this.Cancel();
        int turn = _turn;
        _timer = _time.CreateTimer(
            _ => _post(() =>
            {
                // A tick that was on its way when the wait was ended or started again does nothing.
                if (turn == _turn)
                {
                    due();
                }
            }),
            state: null,
            delay,
            Timeout.InfiniteTimeSpan);
    }

    private void Cancel()
    {
        _turn++;
        _timer?.Dispose();
        _timer = null;
    }
}
