// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace.Omnichannel;

/// <summary>
/// Bounded poll of one friend request. The window is measured with the time provider, never with a counter, and the
/// wait is cancellable so closing the modal ends the poll.
/// </summary>
/// <remarks>Public so the test assembly can reach it without <c>InternalsVisibleTo</c>; not part of the app's API surface.</remarks>
public static class ChannelFriendRequestPoller
{
    /// <summary>Pause between two polls (the server allows 60 polls per 10 s).</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(1500);

    /// <summary>Longest wait; a little above the server's 60 s command lifetime plus 15 s grace, so the server answers <c>expired</c> first.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(90);

    /// <summary>
    /// Polls until the request leaves <see cref="ChannelFriendRequestStatus.Pending"/> or the server refuses a poll.
    /// Returns null when <see cref="Window"/> elapsed while still pending.
    /// </summary>
    public static async Task<ChannelFriendRequestPoll?> WaitAsync(
        IChannelFriendRequestClient client,
        Guid requestId,
        TimeProvider time,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(time);
        long started = time.GetTimestamp();
        do
        {
            ct.ThrowIfCancellationRequested();
            ChannelFriendRequestPoll poll = await client.GetAsync(requestId, ct).ConfigureAwait(true);
            if (poll.Status != OpStatus.Ok || poll.RequestStatus != ChannelFriendRequestStatus.Pending)
            {
                return poll;
            }

            await Task.Delay(Interval, time, ct).ConfigureAwait(true);
        }
        while (time.GetElapsedTime(started) < Window);

        return null;
    }
}
