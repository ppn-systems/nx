// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;

namespace Nx.UI.ViewModels.Workspace.Omnichannel.Contacts;

/// <summary>
/// Bounded poll of one friend request. The window is measured with the time provider, never with a counter, and the
/// wait is cancellable so closing the dialog ends the poll.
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
    /// A poll that faults, is rate limited or gets no answer is made again: the command runs on without it.
    /// Returns null when <see cref="Window"/> elapsed without an outcome.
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
            ChannelFriendRequestPoll? poll = await ReadAsync(client, requestId, ct).ConfigureAwait(true);
            if (poll is not null && Ends(poll))
            {
                return poll;
            }

            await Task.Delay(Interval, time, ct).ConfigureAwait(true);
        }
        while (time.GetElapsedTime(started) < Window);

        return null;
    }

    // Null when the call got no answer.
    private static async Task<ChannelFriendRequestPoll?> ReadAsync(IChannelFriendRequestClient client, Guid requestId, CancellationToken ct)
    {
        try
        {
            return await client.GetAsync(requestId, ct).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
        {
            return null;
        }
    }

    // A refusal stays a refusal however often it is asked; a finished request has its outcome.
    private static bool Ends(ChannelFriendRequestPoll poll)
        => poll.Status is OpStatus.Forbidden or OpStatus.Unauthorized or OpStatus.NotFound or OpStatus.Unavailable
            || (poll.Status == OpStatus.Ok && poll.RequestStatus != ChannelFriendRequestStatus.Pending);
}
