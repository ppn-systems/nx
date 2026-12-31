// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Domain.Identifiers;
using Nx.Host.Omnichannel;
using Xunit;

namespace Nx.Host.Tests.Omnichannel.Inbound;

public sealed class OrganizationDispatchQueueTests : IDisposable
{
    private const int Slots = 4;
    private const int Limit = 2;
    private static readonly TimeSpan s_slowAfter = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(10);

    private readonly FakeTimeProvider _time = new();
    private readonly Channel<string> _started = Channel.CreateUnbounded<string>();
    private readonly ConcurrentDictionary<string, TaskCompletionSource> _gates = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<(OrganizationId Organization, string Channel, int Count)> _dropped = new();
    private readonly OrganizationDispatchQueue _queue;

    public OrganizationDispatchQueueTests()
        => this._queue = new OrganizationDispatchQueue(
            Slots, static channel => channel == "b" ? Limit + 1 : Limit, s_slowAfter, this._time, (organization, channel, count) => this._dropped.Enqueue((organization, channel, count)));

    public void Dispose() => this._queue.Dispose();

    [Fact]
    public async Task HealthyOrganization_GoesOn_WhileFourOthersStall()
    {
        for (int i = 0; i < Slots; i++)
        {
            this.Enqueue(OrganizationId.NewVersion7(), "a", $"stalled{i}");
        }

        _ = await this.NextStartedAsync(Slots).ConfigureAwait(true);
        this.Enqueue(OrganizationId.NewVersion7(), "a", "healthy");

        this._time.Advance(s_slowAfter);

        Assert.Equal(["healthy"], await this.NextStartedAsync(1).ConfigureAwait(true));
        await this.ReleaseAllAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task SlowOrganizations_DoNotTakeTheFirstSlotsAgain()
    {
        for (int i = 0; i < Slots; i++)
        {
            OrganizationId stalled = OrganizationId.NewVersion7();
            this.Enqueue(stalled, "a", $"first{i}");
            this.Enqueue(stalled, "a", $"second{i}");
        }

        _ = await this.NextStartedAsync(Slots).ConfigureAwait(true);
        this._time.Advance(s_slowAfter);
        for (int i = 0; i < Slots; i++)
        {
            this.Gate($"first{i}").SetResult();
        }

        // The second runs are stalled too, and the clock stands still from here on.
        _ = await this.NextStartedAsync(Slots).ConfigureAwait(true);
        string[] healthy = [.. Enumerable.Range(0, Slots).Select(static i => $"healthy{i}")];
        foreach (string name in healthy)
        {
            this.Enqueue(OrganizationId.NewVersion7(), "a", name);
        }

        Assert.Equal(healthy, (await this.NextStartedAsync(Slots).ConfigureAwait(true)).Order(StringComparer.Ordinal));
        await this.ReleaseAllAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task FullChannel_DropsOnlyItsOwn_AndReportsTheEpisodeOnce()
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        this.Enqueue(organization, "a", "running");
        _ = await this.NextStartedAsync(1).ConfigureAwait(true);
        foreach (string name in (string[])["a1", "a2", "a3", "a4"])
        {
            this.Enqueue(organization, "a", name);
        }

        foreach (string name in (string[])["b1", "b2", "b3"])
        {
            this.Enqueue(organization, "b", name);
        }

        this.OpenAll("running", "a1", "a2", "a3", "a4", "b1", "b2", "b3");

        Assert.Equal(["a1", "a2", "b1", "b2", "b3"], await this.NextStartedAsync(5).ConfigureAwait(true));
        Assert.Equal((organization, "a", 2), Assert.Single(this._dropped));
    }

    [Fact]
    public async Task IdleOrganization_IsNotHeld()
    {
        this.Enqueue(OrganizationId.NewVersion7(), "a", "one");
        this.Enqueue(OrganizationId.NewVersion7(), "a", "two");
        _ = await this.NextStartedAsync(2).ConfigureAwait(true);
        Assert.Equal(2, this._queue.ActiveOrganizations);

        await this.ReleaseAllAsync().ConfigureAwait(true);

        Assert.Equal(0, this._queue.ActiveOrganizations);
    }

    [Fact]
    public async Task Shutdown_WaitsForRunningWork_AndDropsWaitingWork()
    {
        using CancellationTokenSource stop = new();
        OrganizationId organization = OrganizationId.NewVersion7();
        this.Enqueue(organization, "a", "running", stop.Token);
        this.Enqueue(organization, "a", "waiting", stop.Token);
        _ = await this.NextStartedAsync(1).ConfigureAwait(true);

        await stop.CancelAsync().ConfigureAwait(true);
        Task idle = this._queue.WhenIdleAsync();
        Assert.False(idle.IsCompleted);
        this.Gate("running").SetResult();
        await idle.WaitAsync(s_timeout).ConfigureAwait(true);

        Assert.False(this._started.Reader.TryRead(out _));
        Assert.Equal(0, this._queue.ActiveOrganizations);
    }

    private TaskCompletionSource Gate(string name)
        => this._gates.GetOrAdd(name, static _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));

    private void Enqueue(OrganizationId organization, string channel, string name, CancellationToken ct = default)
        => this._queue.Enqueue(
            organization,
            channel,
            name,
            _ =>
            {
                // The gate exists before the start is reported, so ReleaseAllAsync cannot miss it.
                TaskCompletionSource gate = this.Gate(name);
                Assert.True(this._started.Writer.TryWrite(name));
                return gate.Task;
            },
            ct);

    private void OpenAll(params string[] names)
    {
        foreach (string name in names)
        {
            _ = this.Gate(name).TrySetResult();
        }
    }

    private async Task ReleaseAllAsync()
    {
        foreach (TaskCompletionSource gate in this._gates.Values)
        {
            _ = gate.TrySetResult();
        }

        await this._queue.WhenIdleAsync().WaitAsync(s_timeout).ConfigureAwait(false);
    }

    private async Task<List<string>> NextStartedAsync(int count)
    {
        List<string> names = [];
        for (int i = 0; i < count; i++)
        {
            names.Add(await this._started.Reader.ReadAsync().AsTask().WaitAsync(s_timeout).ConfigureAwait(false));
        }

        return names;
    }
}
