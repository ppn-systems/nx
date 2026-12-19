// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.UI.Core.Abstractions;

namespace Nx.UI.ViewModels.Workspace;

public sealed partial class WorkspaceViewModel
{
    private static readonly TimeSpan s_rateLimitNoticeDuration = TimeSpan.FromSeconds(5);

    private IRateLimitWorkspaceSession? _rateLimit;
    private CancellationTokenSource? _rateLimitClear;

    /// <summary>True briefly after a call was finally rejected as rate limited.</summary>
    [ObservableProperty]
    public partial bool IsRateLimited { get; set; }

    private void AttachRateLimit()
    {
        if (_session is not IRateLimitWorkspaceSession rateLimit)
        {
            return;
        }

        _rateLimit = rateLimit;
        rateLimit.RateLimited += this.OnRateLimited;
    }

    private void DetachRateLimit()
    {
        _rateLimit?.RateLimited -= this.OnRateLimited;
        CancellationTokenSource? cts = Interlocked.Exchange(ref _rateLimitClear, null);
        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private void OnRateLimited()
        => _dispatcher.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            this.IsRateLimited = true;
            CancellationTokenSource next = new();
            CancellationTokenSource? previous = Interlocked.Exchange(ref _rateLimitClear, next);
            if (previous is not null)
            {
                previous.Cancel();
                previous.Dispose();
            }

            _ = this.ClearRateLimitAfterDelayAsync(next.Token);
        });

    private async Task ClearRateLimitAfterDelayAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(s_rateLimitNoticeDuration, _time, token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (!_disposed && !token.IsCancellationRequested)
        {
            this.IsRateLimited = false;
        }
    }
}
