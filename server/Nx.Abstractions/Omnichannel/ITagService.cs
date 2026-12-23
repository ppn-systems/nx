// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Domain.Omnichannel.Tags;

namespace Nx.Abstractions.Omnichannel;

/// <summary>Result of listing tags.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="Tags">Tags, ordered for display.</param>
public readonly record struct TagListResult(OpStatus Status, IReadOnlyList<TagRecord> Tags);

/// <summary>Result of creating or updating a tag.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="TagId">The tag id, or <see cref="Guid.Empty"/> on failure.</param>
public readonly record struct TagUpsertOutcome(OpStatus Status, Guid TagId);

/// <summary>Result of tagging many conversations.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="Updated">Number of conversations whose tag set changed.</param>
public readonly record struct BulkTagOutcome(OpStatus Status, int Updated);

/// <summary>
/// Conversation tags: the catalog (managed with <c>omnichannel.conversation.assign</c>) and tag assignment
/// (<c>omnichannel.conversation.handle</c> plus conversation visibility).
/// </summary>
public interface ITagService
{
    /// <summary>Lists the tag catalog (any omnichannel reader).</summary>
    Task<TagListResult> ListAsync(RequestContext context, bool includeArchived, CancellationToken ct = default);

    /// <summary>Creates (<paramref name="tagId"/> empty) or updates a tag.</summary>
    Task<TagUpsertOutcome> UpsertAsync(RequestContext context, Guid tagId, string name, uint colorArgb, CancellationToken ct = default);

    /// <summary>Archives or restores a tag.</summary>
    Task<OpStatus> SetArchivedAsync(RequestContext context, Guid tagId, bool archived, CancellationToken ct = default);

    /// <summary>
    /// Replaces the active tags of one conversation; attached archived tags stay. Refused when the conversation would hold
    /// too many tags.
    /// </summary>
    Task<OpStatus> SetConversationTagsAsync(RequestContext context, Guid conversationId, IReadOnlyList<Guid> tagIds, CancellationToken ct = default);

    /// <summary>
    /// Adds and removes tags on up to 100 conversations, all-or-nothing. Removal also takes archived tags off.
    /// </summary>
    Task<BulkTagOutcome> BulkTagAsync(
        RequestContext context,
        IReadOnlyList<Guid> conversationIds,
        IReadOnlyList<Guid> addTagIds,
        IReadOnlyList<Guid> removeTagIds,
        CancellationToken ct = default);
}
