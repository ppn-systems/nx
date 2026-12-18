// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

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
public readonly record struct OmniTagListResult(OpStatus Status, IReadOnlyList<OmniTagRecord> Tags);

/// <summary>Result of creating or updating a tag.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="TagId">The tag id, or <see cref="Guid.Empty"/> on failure.</param>
public readonly record struct OmniTagUpsertOutcome(OpStatus Status, Guid TagId);

/// <summary>Result of tagging many conversations.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="Updated">Number of conversations whose tag set changed.</param>
public readonly record struct OmniBulkTagOutcome(OpStatus Status, int Updated);

/// <summary>
/// Conversation tags: the catalog (managed with <c>omnichannel.conversation.assign</c>) and tag assignment
/// (<c>omnichannel.conversation.handle</c> plus conversation visibility).
/// </summary>
public interface IOmniTagService
{
    /// <summary>Lists the tag catalog (any omnichannel reader).</summary>
    Task<OmniTagListResult> ListAsync(RequestContext context, bool includeArchived, CancellationToken ct = default);

    /// <summary>Creates (<paramref name="tagId"/> empty) or updates a tag.</summary>
    Task<OmniTagUpsertOutcome> UpsertAsync(RequestContext context, Guid tagId, string name, uint colorArgb, CancellationToken ct = default);

    /// <summary>Archives or restores a tag.</summary>
    Task<OpStatus> SetArchivedAsync(RequestContext context, Guid tagId, bool archived, CancellationToken ct = default);

    /// <summary>Reorders the active tag catalog.</summary>
    Task<OpStatus> ReorderAsync(RequestContext context, IReadOnlyList<Guid> orderedTagIds, CancellationToken ct = default);

    /// <summary>Replaces the tags of one conversation.</summary>
    Task<OpStatus> SetConversationTagsAsync(RequestContext context, Guid conversationId, IReadOnlyList<Guid> tagIds, CancellationToken ct = default);

    /// <summary>Adds and removes tags on up to 100 conversations, all-or-nothing.</summary>
    Task<OmniBulkTagOutcome> BulkTagAsync(
        RequestContext context,
        IReadOnlyList<Guid> conversationIds,
        IReadOnlyList<Guid> addTagIds,
        IReadOnlyList<Guid> removeTagIds,
        CancellationToken ct = default);
}
