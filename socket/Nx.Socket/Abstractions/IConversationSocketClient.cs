// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Socket.Omnichannel;

namespace Nx.Socket.Abstractions;

/// <summary>Omnichannel conversations: list, assignment, markers and read state.</summary>
public interface IConversationSocketClient
{
    /// <summary>Synchronizes the conversations visible to the caller.</summary>
    Task<SyncConversationsOutcome> SyncConversationsAsync(int limit, CancellationToken ct = default);

    /// <summary>Reads one conversation visible to the caller.</summary>
    Task<GetConversationOutcome> GetConversationAsync(Guid conversationId, CancellationToken ct = default);

    /// <summary>Replaces the assignee list of a conversation.</summary>
    Task<OpStatus> SetConversationAssigneesAsync(
        Guid conversationId,
        IReadOnlyList<Guid> assigneeMemberIds,
        CancellationToken ct = default);

    /// <summary>Marks a conversation read up to <paramref name="upToSeq"/>.</summary>
    Task<OpStatus> MarkConversationReadAsync(
        Guid conversationId,
        long upToSeq,
        CancellationToken ct = default);

    /// <summary>Sets a pin, mute or manual-unread marker on a conversation; the server re-checks the caller's right.</summary>
    Task<OpStatus> SetConversationMarkerAsync(Guid conversationId, ConversationMarkerKind kind, bool enabled, long muteUntilUnixMs, CancellationToken ct = default);

    /// <summary>Subscribes to live omnichannel conversation change pushes.</summary>
    IDisposable SubscribeConversationChanges(Action<ConversationSnapshot> callback);

    /// <summary>Subscribes to the ids of conversations the member could see and no longer can.</summary>
    IDisposable SubscribeConversationRemovals(Action<Guid> callback);

    /// <summary>Subscribes to live conversation marker (pin, mute, manual-unread) pushes.</summary>
    IDisposable SubscribeConversationMarkerChanges(Action<ConversationMarkerSnapshot> callback);
}
