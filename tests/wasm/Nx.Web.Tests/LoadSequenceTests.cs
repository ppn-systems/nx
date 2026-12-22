// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Web.ViewModels.Screens;
using Xunit;

namespace Nx.Web.Tests;

public sealed class LoadSequenceTests
{
    [Fact]
    public void Begin_ReturnsIncreasingTickets()
    {
        LoadSequence sequence = new();

        long first = sequence.Begin();
        long second = sequence.Begin();

        Assert.True(second > first);
    }

    [Fact]
    public void IsCurrent_OnlyForNewestTicket()
    {
        LoadSequence sequence = new();
        long older = sequence.Begin();
        long newer = sequence.Begin();

        Assert.False(sequence.IsCurrent(older));
        Assert.True(sequence.IsCurrent(newer));
    }

    [Fact]
    public async Task RunAsync_SetsLoadingAndClearsErrorBeforeBodyRuns()
    {
        LoadSequence sequence = new();
        bool loading = false;
        string? error = "x";
        bool loadingInBody = false;
        string? errorInBody = "unset";

        await sequence.RunAsync(v => loading = v, k => error = k, _ =>
        {
            loadingInBody = loading;
            errorInBody = error;
            return Task.CompletedTask;
        }, CancellationToken.None);

        Assert.True(loadingInBody);
        Assert.Null(errorInBody);
        Assert.False(loading);
    }

    [Fact]
    public async Task RunAsync_TransportFailure_SetsNetworkOnlyForNewestTicket()
    {
        LoadSequence sequence = new();
        bool loading = false;
        string? error = null;

        await sequence.RunAsync(v => loading = v, k => error = k, _ => throw new InvalidOperationException(), CancellationToken.None);

        Assert.Equal(ScreenErrors.Network, error);
        Assert.False(loading);
    }

    [Fact]
    public async Task RunAsync_SupersededTransportFailure_IsDropped()
    {
        LoadSequence sequence = new();
        bool loading = false;
        string? error = null;
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource releaseA = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task a = sequence.RunAsync(v => loading = v, k => error = k, async _ =>
        {
            started.SetResult();
            await releaseA.Task.ConfigureAwait(true);
            throw new InvalidOperationException();
        }, CancellationToken.None);
        await started.Task.ConfigureAwait(true);
        TaskCompletionSource releaseB = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task b = sequence.RunAsync(v => loading = v, k => error = k, _ => releaseB.Task, CancellationToken.None);

        releaseA.SetResult();
        await a.ConfigureAwait(true);

        Assert.Null(error);
        Assert.True(loading);

        releaseB.SetResult();
        await b.ConfigureAwait(true);

        Assert.Null(error);
        Assert.False(loading);
    }

    [Fact]
    public async Task RunAsync_Cancellation_Propagates()
    {
        LoadSequence sequence = new();
        string? error = null;
        using CancellationTokenSource cts = new();
        await cts.CancelAsync();

        _ = await Assert.ThrowsAsync<OperationCanceledException>(() =>
            sequence.RunAsync(_ => { }, k => error = k, _ => throw new OperationCanceledException(cts.Token), cts.Token));

        Assert.Null(error);
    }

    [Fact]
    public async Task RunAsync_CancellationTheCallerDidNotAskFor_IsANetworkError()
    {
        LoadSequence sequence = new();
        bool loading = false;
        string? error = null;

        await sequence.RunAsync(v => loading = v, k => error = k, _ => throw new OperationCanceledException(), CancellationToken.None);

        Assert.Equal(ScreenErrors.Network, error);
        Assert.False(loading);
    }
}
