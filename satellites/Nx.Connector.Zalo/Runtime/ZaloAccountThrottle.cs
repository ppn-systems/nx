// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http;
using Nx.Domain.Omnichannel.Conversations;
using Zalo.Net.Contracts.Exceptions;

namespace Nx.Connector.Zalo.Runtime;

/// <summary>
/// Per-account provider throttle state shared by everything that calls the provider for an account (the conversation markers, the
/// history reads and backfill, the poll commands): a block seen by one pauses all of them, with the back-off of
/// <see cref="ConversationMarkerPolicy.BlockBackoff(int)"/>.
/// </summary>
internal sealed class ZaloAccountThrottle
{
    private static readonly string s_throttleText = "HTTP " + ((int)System.Net.HttpStatusCode.TooManyRequests).ToString(CultureInfo.InvariantCulture);

    private readonly ConcurrentDictionary<Guid, BlockState> _blocks = new();

    /// <summary>Returns whether the account is paused at <paramref name="now"/>.</summary>
    public bool IsBlocked(Guid channelAccountId, DateTimeOffset now, out DateTimeOffset until)
    {
        if (_blocks.TryGetValue(channelAccountId, out BlockState? block))
        {
            lock (block)
            {
                if (block.Until > now)
                {
                    until = block.Until;
                    return true;
                }
            }
        }

        until = default;
        return false;
    }

    /// <summary>Records one more consecutive block and returns the pause.</summary>
    public TimeSpan RegisterBlock(Guid channelAccountId, DateTimeOffset now)
    {
        BlockState state = _blocks.GetOrAdd(channelAccountId, static _ => new BlockState());
        lock (state)
        {
            state.Consecutive++;
            TimeSpan backoff = ConversationMarkerPolicy.BlockBackoff(state.Consecutive);
            state.Until = now + backoff;
            return backoff;
        }
    }

    /// <summary>Forgets the block counter of the account after a successful call.</summary>
    public void Clear(Guid channelAccountId) => _ = _blocks.TryRemove(channelAccountId, out _);

    /// <summary>Returns whether a provider failure signals throttling (HTTP 429 only; a bare number in a message is not a block).</summary>
    public static bool LooksLikeBlock(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        if (exception is ZaloApiException { Code: 429 })
        {
            return true;
        }

        if (exception is HttpRequestException { StatusCode: System.Net.HttpStatusCode.TooManyRequests })
        {
            return true;
        }

        // Zalo.Net reports a throttled call as "HTTP <status> ..." text; anchoring on "HTTP " keeps an unrelated number from
        // being read as a throttle (which would release the row without consuming an attempt). The status comes from the framework enum.
        string message = exception.Message;
        return message.Contains(s_throttleText, StringComparison.Ordinal);
    }

    private sealed class BlockState
    {
        public int Consecutive { get; set; }

        public DateTimeOffset Until { get; set; }
    }
}
