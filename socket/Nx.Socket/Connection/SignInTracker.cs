// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nalix.SDK.Transport;

namespace Nx.Socket.Connection;

/// <summary>
/// Who is signed in on the latest connection of a <see cref="SocketSession"/> that had a sign-in, and the wait of a pure
/// read for the next one.
/// </summary>
internal sealed class SignInTracker
{
    private readonly Lock _lock = new();
    private SignIn? _latest;
    private int _ended;
    private TaskCompletionSource _news = NewNews();

    /// <summary>The sign-in of <paramref name="connection"/>; null when it has none.</summary>
    public SignIn? On(WebSocketSession connection)
    {
        lock (_lock)
        {
            return _latest is { } latest && ReferenceEquals(latest.Connection, connection) ? latest : null;
        }
    }

    /// <summary>Records that the server signed a member in on <paramref name="connection"/>.</summary>
    public void Note(WebSocketSession connection, Guid organizationId, Guid memberId)
    {
        lock (_lock)
        {
            _latest = new SignIn(connection, organizationId, memberId, _ended);
            this.Tell();
        }
    }

    /// <summary>Ends every wait: a sign-out, another sign-in by hand, a refused resume or a dispose.</summary>
    public void EndWaits()
    {
        lock (_lock)
        {
            _ended++;
            _latest = null;
            this.Tell();
        }
    }

    /// <summary>
    /// Waits for a later connection signed in as the member of <paramref name="sender"/>.
    /// </summary>
    /// <returns>
    /// Null when somebody else signed in, the waits were ended, or <paramref name="deadline"/> (a
    /// <see cref="Environment.TickCount64"/> value) passed.
    /// </returns>
    public async Task<WebSocketSession?> NextAsync(SignIn sender, long deadline, CancellationToken ct)
    {
        while (true)
        {
            Task news;
            lock (_lock)
            {
                if (_ended != sender.Ended)
                {
                    return null;
                }

                if (_latest is { } latest && !ReferenceEquals(latest.Connection, sender.Connection) && latest.Connection.IsConnected)
                {
                    return latest.OrganizationId == sender.OrganizationId && latest.MemberId == sender.MemberId
                        ? latest.Connection
                        : null;
                }

                news = _news.Task;
            }

            long left = deadline - Environment.TickCount64;
            if (left <= 0)
            {
                return null;
            }

            try
            {
                await news.WaitAsync(TimeSpan.FromMilliseconds(left), ct).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                return null;
            }
        }
    }

    private static TaskCompletionSource NewNews() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Called under the lock.
    private void Tell()
    {
        TaskCompletionSource news = _news;
        _news = NewNews();
        _ = news.TrySetResult();
    }

    /// <summary>A sign-in the server answered, and how often the waits had been ended by then.</summary>
    internal sealed record SignIn(WebSocketSession Connection, Guid OrganizationId, Guid MemberId, int Ended);
}
