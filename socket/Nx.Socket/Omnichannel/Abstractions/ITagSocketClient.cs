// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Omnichannel.Conversations;

namespace Nx.Socket.Omnichannel.Abstractions;

/// <summary>Conversation tags.</summary>
public interface ITagSocketClient
{
    /// <summary>Lists the organization tag catalog.</summary>
    Task<ListTagsOutcome> ListTagsAsync(bool includeArchived, CancellationToken ct = default);

    /// <summary>Creates (empty id) or renames/recolors a tag.</summary>
    Task<UpsertTagOutcome> UpsertTagAsync(Guid tagId, string name, uint colorArgb, CancellationToken ct = default);

    /// <summary>Archives or restores a tag.</summary>
    Task<OpStatus> ArchiveTagAsync(Guid tagId, bool archived, CancellationToken ct = default);

    /// <summary>Replaces the full tag set of one conversation.</summary>
    Task<OpStatus> SetConversationTagsAsync(Guid conversationId, IReadOnlyList<Guid> tagIds, CancellationToken ct = default);

    /// <summary>Adds and removes tags on many conversations all-or-nothing.</summary>
    Task<OpStatus> BulkTagConversationsAsync(
        IReadOnlyList<Guid> conversationIds,
        IReadOnlyList<Guid> addTagIds,
        IReadOnlyList<Guid> removeTagIds,
        CancellationToken ct = default);

    /// <summary>Subscribes to tag catalog change pushes.</summary>
    IDisposable SubscribeTagsChanged(Action<IReadOnlyList<TagSnapshot>> callback);
}
