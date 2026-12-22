// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Satellites.Runtime.Outbound;
using Xunit;

namespace Nx.Satellites.Runtime.Tests;

public sealed class ProviderCallTests
{
    private static readonly TimeSpan s_limit = TimeSpan.FromSeconds(30);

    private readonly FakeTimeProvider _time = new();

    [Fact]
    public async Task NoEntryPoint_AcceptsACallWithoutALimit()
    {
        int calls = 0;
        Task<int> Call(CancellationToken ct) => Task.FromResult(++calls);

        foreach (TimeSpan limit in new[] { Timeout.InfiniteTimeSpan, TimeSpan.Zero })
        {
            _ = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ProviderCall.RunAsync(limit, _time, Call, CancellationToken.None)).ConfigureAwait(true);
            _ = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ProviderCall.ReadAsync(limit, _time, Call, CancellationToken.None)).ConfigureAwait(true);
            _ = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ProviderCall.RunUntilStoppedAsync(limit, _time, Call, CancellationToken.None)).ConfigureAwait(true);
        }

        Assert.Equal(0, calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACallThatIgnoresItsToken_EndsAtTheLimit_AndItsLateAnswerIsDropped(bool read)
    {
        TaskCompletionSource<int> answer = new();
        Task<int> call = read
            ? ProviderCall.ReadAsync(s_limit, _time, _ => answer.Task, CancellationToken.None)
            : ProviderCall.RunAsync(s_limit, _time, _ => answer.Task, CancellationToken.None);

        _time.Advance(s_limit);

        _ = await Assert.ThrowsAsync<ProviderCallTimedOutException>(() => call.WaitAsync(TimeSpan.FromSeconds(15))).ConfigureAwait(true);
        Assert.True(answer.TrySetException(new InvalidOperationException("late")));
    }

    [Fact]
    public async Task Read_EndsAtOnceOnStop_AndIsNotATimeOut()
    {
        using CancellationTokenSource stop = new();
        TaskCompletionSource<int> answer = new();
        Task<int> call = ProviderCall.ReadAsync(s_limit, _time, _ => answer.Task, stop.Token);

        await stop.CancelAsync().ConfigureAwait(true);

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call.WaitAsync(TimeSpan.FromSeconds(15))).ConfigureAwait(true);
    }
}
