// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Abstractions;

/// <summary>
/// Isolated per-scope workspace session abstraction backed either by a live socket or an offline showcase.
/// </summary>
public interface IWorkspaceSession
    : IChatWorkspaceSession,
      IOmnichannelWorkspaceSession,
      IAccountWorkspaceSession,
      IConversationLabelWorkspaceSession,
      IProfileWorkspaceSession,
      IRoomManagementWorkspaceSession,
      IContactWorkspaceSession,
      ILocalCacheWorkspaceSession,
      IChatMessageActionWorkspaceSession,
      IChannelMessageRecallWorkspaceSession
{
    /// <summary>
    /// Lists non-member channels reviewable in read-only oversee mode (every call is audited server-side).
    /// Sessions without oversee support answer <see cref="OpStatus.Forbidden"/>.
    /// </summary>
    Task<(OpStatus Status, bool HasMore, IReadOnlyList<ConversationRoomItem> Rooms)> ListOverseeRoomsAsync(
        Guid afterRoomId,
        int limit = 50,
        CancellationToken ct = default)
        => Task.FromResult((OpStatus.Forbidden, false, (IReadOnlyList<ConversationRoomItem>)[]));

    /// <summary>
    /// Reads a page of a non-member channel's history strictly before <paramref name="beforeRoomSeq"/> (<c>0</c> = newest).
    /// Results are memory-only and never reach the local store. Sessions without oversee support answer <see cref="OpStatus.Forbidden"/>.
    /// </summary>
    Task<(OpStatus Status, bool HasMore, IReadOnlyList<ChatMessageItem> Messages)> ReadOverseeRoomHistoryAsync(
        Guid roomId,
        long beforeRoomSeq,
        int limit = 50,
        CancellationToken ct = default)
        => Task.FromResult((OpStatus.Forbidden, false, (IReadOnlyList<ChatMessageItem>)[]));
}
