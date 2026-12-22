// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.UI.Core.Abstractions;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>Neutral, auto-clearing "too many requests" notice shown after a call was finally rate limited.</summary>
public sealed partial class RateLimitBannerViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan s_noticeDuration = TimeSpan.FromSeconds(5);

    private readonly IRateLimitWorkspaceSession? _source;
    private readonly IUIDispatcher _dispatcher;
    private readonly TimeProvider _time;
    private CancellationTokenSource? _clear;
    private bool _disposed;

    /// <summary>Initializes the banner and subscribes when <paramref name="session"/> reports rate limiting.</summary>
    public RateLimitBannerViewModel(object session, IUIDispatcher dispatcher, TimeProvider time)
    {
        _dispatcher = dispatcher;
        _time = time;
        _source = session as IRateLimitWorkspaceSession;
        _source?.RateLimited += this.OnRateLimited;
    }

    /// <summary>True briefly after a call was finally rejected as rate limited.</summary>
    [ObservableProperty]
    public partial bool IsVisible { get; set; }

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        _source?.RateLimited -= this.OnRateLimited;
        this.Restart(null);
    }

    private void OnRateLimited()
        => _dispatcher.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            this.IsVisible = true;
            CancellationTokenSource next = new();
            this.Restart(next);
            _ = this.ClearAfterDelayAsync(next.Token);
        });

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
