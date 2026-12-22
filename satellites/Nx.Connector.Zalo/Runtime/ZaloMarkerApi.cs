// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Zalo.Net;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Runtime;

/// <summary>The Zalo calls that set and read conversation pin, mute and unread markers; replaced by a fake in tests. Thread ids are passed bare.</summary>
internal interface IZaloMarkerApi
{
    /// <summary>Pins or unpins a conversation.</summary>
    Task SetPinnedAsync(ZaloSession session, string threadId, ZaloThreadType threadType, bool pin, CancellationToken ct);

    /// <summary>Mutes a conversation for <paramref name="durationSeconds"/> (<c>-1</c> forever) or lifts the mute.</summary>
    Task SetMutedAsync(ZaloSession session, string threadId, ZaloThreadType threadType, bool mute, long durationSeconds, CancellationToken ct);

    /// <summary>Sets or clears the manual unread mark of a conversation.</summary>
    Task SetUnreadMarkAsync(ZaloSession session, string threadId, ZaloThreadType threadType, bool unread, CancellationToken ct);

    /// <summary>Reads the thread ids of the pinned conversations.</summary>
    Task<IReadOnlyList<string>> GetPinnedAsync(ZaloSession session, CancellationToken ct);

    /// <summary>Reads the muted conversations (expired mutes are already dropped by the client).</summary>
    Task<IReadOnlyList<ZaloMutedConversation>> GetMutedAsync(ZaloSession session, CancellationToken ct);

    /// <summary>Reads the conversations manually marked unread.</summary>
    Task<IReadOnlyList<ZaloUnreadMark>> GetUnreadMarksAsync(ZaloSession session, CancellationToken ct);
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

    public async Task<IReadOnlyList<string>> GetPinnedAsync(ZaloSession session, CancellationToken ct)
    {
        using ZaloWebClient client = new(null);
        return await client.GetPinnedConversationsAsync(session, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ZaloMutedConversation>> GetMutedAsync(ZaloSession session, CancellationToken ct)
    {
        using ZaloWebClient client = new(null);
        return await client.GetMutedConversationsAsync(session, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ZaloUnreadMark>> GetUnreadMarksAsync(ZaloSession session, CancellationToken ct)
    {
        using ZaloWebClient client = new(null);
        return await client.GetUnreadMarksAsync(session, ct).ConfigureAwait(false);
    }
}
