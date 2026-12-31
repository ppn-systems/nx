// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Web.ViewModels.Screens.People.Bulk;
using Xunit;

namespace Nx.Web.Tests.People.Bulk;

public sealed class BulkRunnerTests
{
    private readonly List<TimeSpan> _delays = [];
    private readonly List<string> _sent = [];
    private bool _offline;
    private Action? _onDelay;

    [Fact]
    public async Task Run_SendsOneAfterAnother_PacedBelowTheRateLimit()
    {
        BulkItem[] items = Items("a", "b", "c");

        await this.RunAsync(this.Runner(), items, _ => OpStatus.Ok).ConfigureAwait(true);

        Assert.Equal(["a", "b", "c"], _sent);
        Assert.All(items, static i => Assert.Equal(BulkState.Done, i.State));
        Assert.Equal([BulkRunner.Interval, BulkRunner.Interval], _delays);
    }

    [Fact]
    public async Task Run_RefusedItem_DoesNotStopTheRest()
    {
        BulkItem[] items = Items("a", "b", "c");

        await this.RunAsync(this.Runner(), items, i => i.Name == "b" ? OpStatus.Forbidden : OpStatus.Ok).ConfigureAwait(true);

        Assert.Equal([BulkState.Done, BulkState.Refused, BulkState.Done], items.Select(static i => i.State));
        Assert.Equal("Refused_Forbidden", items[1].ReasonKey);
    }

    [Fact]
    public async Task Run_RightGone_StopsAndMarksTheRestNotTried()
    {
        BulkItem[] items = Items("a", "b", "c");
        bool right = true;

        await this.RunAsync(this.Runner(), items, i => i.Name == "b" && !(right = false) ? OpStatus.Forbidden : OpStatus.Ok, () => right).ConfigureAwait(true);

        Assert.Equal(["a", "b"], _sent);
        Assert.Equal([BulkState.Done, BulkState.Refused, BulkState.NotTried], items.Select(static i => i.State));
        Assert.Equal("Bulk_Stopped_Right", items[2].ReasonKey);
    }

    [Fact]
    public async Task Run_SessionGone_Stops()
    {
        BulkItem[] items = Items("a", "b");
        BulkRunner runner = this.Runner();

        await this.RunAsync(runner, items, static _ => OpStatus.Unauthorized).ConfigureAwait(true);

        Assert.Equal(["a"], _sent);
        Assert.All(items, static i => Assert.Equal(BulkState.NotTried, i.State));
        Assert.Equal("Bulk_Stopped_Session", runner.StoppedKey);
    }

    [Fact]
    public async Task Run_Stop_FinishesTheRequestInFlightOnly()
    {
        BulkItem[] items = Items("a", "b", "c");
        BulkRunner runner = this.Runner();

        await this.RunAsync(runner, items, _ =>
        {
            runner.Stop();
            return OpStatus.Ok;
        }).ConfigureAwait(true);

        Assert.Equal(["a"], _sent);
        Assert.Equal([BulkState.Done, BulkState.NotTried, BulkState.NotTried], items.Select(static i => i.State));
        Assert.Equal("Bulk_Stopped_User", items[1].ReasonKey);
    }

    [Fact]
    public async Task Run_Reconnect_WaitsForTheConnectionThenGoesOn()
    {
        BulkItem[] items = Items("a", "b");
        int waits = 0;
        _onDelay = () =>
        {
            if (_offline && ++waits == 3)
            {
                _offline = false;
            }
        };

        await this.RunAsync(this.Runner(), items, i =>
        {
            _offline = i.Name == "a";
            return OpStatus.Ok;
        });

        Assert.All(items, static i => Assert.Equal(BulkState.Done, i.State));
        Assert.Equal(["a", "b"], _sent);
    }

    [Fact]
    public async Task Run_ConnectionGoneForLong_EndsTheRun()
    {
        BulkItem[] items = Items("a", "b");
        _offline = true;
        BulkRunner runner = this.Runner();

        await this.RunAsync(runner, items, static _ => OpStatus.Ok).ConfigureAwait(true);

        Assert.Empty(_sent);
        Assert.All(items, static i => Assert.Equal(BulkState.NotTried, i.State));
        Assert.Equal("Bulk_Stopped_Offline", runner.StoppedKey);
        Assert.Equal(BulkRunner.MaxOfflineSeconds, _delays.Count);
    }

    [Theory]
    [InlineData(OpStatus.RateLimited)]
    [InlineData(OpStatus.Unavailable)]
    public async Task Run_TransientRefusal_IsRetriedWithBackOff(OpStatus transient)
    {
        BulkItem[] items = Items("a");
        int calls = 0;

        await this.RunAsync(this.Runner(), items, _ => ++calls < 3 ? transient : OpStatus.Ok).ConfigureAwait(true);

        Assert.Equal(BulkState.Done, items[0].State);
        Assert.Equal([TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)], _delays);
    }

    [Fact]
    public async Task Run_AlwaysRateLimited_IsRefusedAfterTheAttempts()
    {
        BulkItem[] items = Items("a");

        await this.RunAsync(this.Runner(), items, static _ => OpStatus.RateLimited).ConfigureAwait(true);

        Assert.Equal(BulkRunner.MaxAttempts, _sent.Count);
        Assert.Equal(BulkState.Refused, items[0].State);
        Assert.Equal("Error_RateLimited", items[0].ReasonKey);
    }

    [Fact]
    public async Task Run_NoAnswerEver_IsUnsureAndTheRestRuns()
    {
        BulkItem[] items = Items("a", "b");

        await this.RunAsync(this.Runner(), items, static i => i.Name == "a" ? throw new TimeoutException() : OpStatus.Ok).ConfigureAwait(true);

        Assert.Equal([BulkState.Unsure, BulkState.Done], items.Select(static i => i.State));
        Assert.Equal("Bulk_Reason_Unsure", items[0].ReasonKey);
    }

    [Fact]
    public async Task Run_ConflictAfterALostAnswer_IsUnsure()
    {
        BulkItem[] items = Items("a");
        int calls = 0;

        await this.RunAsync(this.Runner(), items, _ => ++calls == 1 ? throw new TimeoutException() : OpStatus.Conflict).ConfigureAwait(true);

        Assert.Equal(BulkState.Unsure, items[0].State);
    }

    [Fact]
    public async Task Run_Fault_IsUnsure_NotRefused()
    {
        BulkItem[] items = Items("a", "b");

        await this.RunAsync(this.Runner(), items, static i => i.Name == "a" ? OpStatus.Fault : OpStatus.Ok).ConfigureAwait(true);

        Assert.Equal(["a", "b"], _sent);
        Assert.Equal((BulkState.Unsure, "Bulk_Reason_Unsure"), (items[0].State, items[0].ReasonKey));
    }

    [Fact]
    public async Task Run_PageLeft_SendsNothingMore()
    {
        BulkItem[] items = Items("a", "b", "c");
        using CancellationTokenSource left = new();

        await this.RunAsync(this.Runner(), items, i =>
        {
            left.Cancel();
            return OpStatus.Ok;
        }, ct: left.Token).ConfigureAwait(true);

        Assert.Equal(["a"], _sent);
        Assert.Equal([BulkState.Done, BulkState.NotTried, BulkState.NotTried], items.Select(static i => i.State));
    }

    private static BulkItem[] Items(params string[] names) => [.. names.Select(static n => new BulkItem { Name = n })];

    private BulkRunner Runner()
        => new(() => _offline, (time, ct) =>
        {
            ct.ThrowIfCancellationRequested();
            _delays.Add(time);
            _onDelay?.Invoke();
            return Task.CompletedTask;
        });

    private Task RunAsync(BulkRunner runner, BulkItem[] items, Func<BulkItem, OpStatus> answer, Func<bool>? right = null, CancellationToken ct = default)
        => runner.RunAsync(
            items,
            () => this,
            (_, item, _) =>
            {
                _sent.Add(item.Name);
                return Task.FromResult(answer(item));
            },
            right ?? (static () => true),
            static status => "Refused_" + status,
            ct: ct);
}
