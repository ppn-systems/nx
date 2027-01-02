// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Threading;
using Nx.Domain.Omnichannel.Friends;

namespace Nx.Connector.Zalo.Commands;

/// <summary>
/// What friend requests and answers of one channel account share: one gate, so that the commands run one after another and
/// the outcome of a block is on record before the next one asks whether the account is paused, and the pause itself. The
/// process holds one instance for both handlers, or a block found by one no longer pauses the other.
/// </summary>
internal sealed class ZaloFriendTurns
{
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _accountGates = new();

    // Blocks whose row could not be written (the write failed, or the Host had already expired the row): they pause too.
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _unrecordedBlocks = new();

    // Lives as long as the process: one per channel account, and never disposed while a command could still release it.
    public SemaphoreSlim GateFor(Guid accountId) => _accountGates.GetOrAdd(accountId, static _ => new SemaphoreSlim(1, 1));

    /// <summary>Holds a block until <see cref="BlockRecorded"/> says that its row says so itself.</summary>
    public void BlockFound(Guid accountId, DateTimeOffset at) => _unrecordedBlocks[accountId] = at;

    public void BlockRecorded(Guid accountId) => _ = _unrecordedBlocks.TryRemove(accountId, out _);

    public bool IsPaused(Guid accountId, ChannelFriendBlockStreak streak, DateTimeOffset now)
    {
        if (streak.LastBlockedAt is DateTimeOffset lastBlocked && now < lastBlocked + ChannelFriendRequestPolicy.PauseFor(streak.Count))
        {
            return true;
        }

        return _unrecordedBlocks.TryGetValue(accountId, out DateTimeOffset unrecorded)
            && now < unrecorded + ChannelFriendRequestPolicy.PauseFor(streak.Count + 1);
    }
}
