// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading;
using System.Threading.Tasks;
using Zalo.Net;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Runtime;

/// <summary>The Zalo calls that set conversation pin, mute and unread markers; replaced by a fake in tests. Thread ids are passed bare.</summary>
internal interface IZaloMarkerApi
{
    /// <summary>Pins or unpins a conversation.</summary>
    Task SetPinnedAsync(ZaloSession session, string threadId, ZaloThreadType threadType, bool pin, CancellationToken ct);

    /// <summary>Mutes a conversation for <paramref name="durationSeconds"/> (<c>-1</c> forever) or lifts the mute.</summary>
    Task SetMutedAsync(ZaloSession session, string threadId, ZaloThreadType threadType, bool mute, long durationSeconds, CancellationToken ct);

    /// <summary>Sets or clears the manual unread mark of a conversation.</summary>
    Task SetUnreadMarkAsync(ZaloSession session, string threadId, ZaloThreadType threadType, bool unread, CancellationToken ct);
}

/// <summary>Zalo.Net implementation of <see cref="IZaloMarkerApi"/>; the calls are instance calls, the session carries the cookies.</summary>
internal sealed class ZaloMarkerApi : IZaloMarkerApi
{
    public async Task SetPinnedAsync(ZaloSession session, string threadId, ZaloThreadType threadType, bool pin, CancellationToken ct)
    {
        using ZaloWebClient client = new(null);
        await client.SetPinnedConversationAsync(session, threadId, threadType, pin, ct).ConfigureAwait(false);
    }

    public async Task SetMutedAsync(ZaloSession session, string threadId, ZaloThreadType threadType, bool mute, long durationSeconds, CancellationToken ct)
    {
        using ZaloWebClient client = new(null);
        await client.SetMuteConversationAsync(session, threadId, threadType, mute, durationSeconds, ct).ConfigureAwait(false);
    }

    public async Task SetUnreadMarkAsync(ZaloSession session, string threadId, ZaloThreadType threadType, bool unread, CancellationToken ct)
    {
        using ZaloWebClient client = new(null);
        await client.SetUnreadMarkAsync(session, threadId, threadType, unread, ct).ConfigureAwait(false);
    }
}
