// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Nx.UI.ViewModels.Workspace.Rooms;

/// <summary>Neutral, auto-clearing notice that the member is no longer in the room that was open.</summary>
public sealed partial class RemovedRoomNoticeViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan s_noticeDuration = TimeSpan.FromSeconds(5);

    private readonly TimeProvider _time;
    private CancellationTokenSource? _clear;
    private bool _disposed;

    internal RemovedRoomNoticeViewModel(TimeProvider time) => _time = time;

    /// <summary>True briefly after the open room was taken away.</summary>
    [ObservableProperty]
    public partial bool IsVisible { get; set; }

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        this.Restart(null);
    }

    /// <summary>Shows the notice; must be called on the UI thread.</summary>
    internal void Show()
    {
        if (_disposed)
        {
            return;
        }

        this.IsVisible = true;
        CancellationTokenSource next = new();
        this.Restart(next);
        _ = this.ClearAfterDelayAsync(next.Token);
    }

    private void Restart(CancellationTokenSource? next)
    {
        CancellationTokenSource? previous = Interlocked.Exchange(ref _clear, next);
        if (previous is not null)
        {
            previous.Cancel();
            previous.Dispose();
        }
    }

    private async Task ClearAfterDelayAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(s_noticeDuration, _time, token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (!_disposed && !token.IsCancellationRequested)
        {
            this.IsVisible = false;
        }
    }
}
