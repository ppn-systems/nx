// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Connector.Zalo.Commands;

/// <summary>One gate per channel account for everything asked about polls: reads and acts go one after another.</summary>
internal sealed class ZaloPollTurns
{
    private readonly ConcurrentDictionary<Guid, AccountTurn> _accounts = new();

    public AccountTurn For(Guid channelAccountId) => _accounts.GetOrAdd(channelAccountId, static _ => new AccountTurn());

    /// <summary>Waits for the gate until <paramref name="latestStart"/>.</summary>
    /// <returns><see langword="false"/> when the turn did not come in time.</returns>
    public static async Task<bool> WaitAsync(AccountTurn turn, DateTimeOffset latestStart, TimeProvider time, CancellationToken ct)
    {
        TimeSpan patience = latestStart - time.GetUtcNow();
        if (patience <= TimeSpan.Zero)
        {
            return false;
        }

        using CancellationTokenSource deadline = new(patience, time);
        using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token, ct);
        try
        {
            await turn.Gate.WaitAsync(either.Token).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return false;
        }
    }

    internal sealed class AccountTurn
    {
        // Lives as long as the process: one per channel account, and never disposed while a command could still release it.
        public SemaphoreSlim Gate { get; } = new(1, 1);

        // Read and written under the gate only.
        public DateTimeOffset NextStart { get; set; }
    }
}
