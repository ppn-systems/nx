// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Abstractions;

/// <summary>Loads older history of an omnichannel conversation on demand. Implementations keep no message text.</summary>
public interface IConversationHistoryClient
{
    /// <summary>
    /// Loads up to <paramref name="limit"/> messages with a room sequence lower than <paramref name="beforeRoomSeq"/>
    /// (which may be negative after an earlier load); when none are stored the page reports a provider fetch.
    /// </summary>
    Task<ConversationHistoryPage> LoadOlderAsync(Guid roomId, long beforeRoomSeq, int limit, CancellationToken ct = default);
}
