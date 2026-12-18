// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Tags;

namespace Nx.Abstractions.Persistence;

/// <summary>
/// Persistence for the organization tag catalog and the conversation-tag join table.
/// Every operation is scoped by <see cref="OrganizationId"/> (fail-closed).
/// </summary>
public interface IOmniTagStore
{
    /// <summary>Lists tags ordered by <c>sort_order</c>, then name.</summary>
    Task<IReadOnlyList<OmniTagRecord>> ListAsync(OrganizationId organizationId, bool includeArchived, CancellationToken ct = default);

    /// <summary>
    /// Creates a tag (<paramref name="tagId"/> unknown) or renames/recolors one. Conflicts on the folded name among
    /// active tags and enforces <paramref name="maxActive"/> when a new active tag is added.
    /// </summary>
    Task<OmniTagUpsertResult> UpsertAsync(
        OrganizationId organizationId,
        Guid tagId,
        string name,
        uint colorArgb,
        MemberId by,
        int maxActive,
        DateTimeOffset now,
        CancellationToken ct = default);

    /// <summary>Archives or restores a tag. Restoring can conflict on the folded name or exceed <paramref name="maxActive"/>.</summary>
    Task<OmniTagWriteStatus> SetArchivedAsync(
        OrganizationId organizationId,
        Guid tagId,
        bool archived,
        int maxActive,
        DateTimeOffset now,
        CancellationToken ct = default);

    /// <summary>Assigns <c>sort_order</c> by position of <paramref name="orderedTagIds"/> in one statement; returns <see langword="false"/> (nothing changed) when an id is unknown.</summary>
    Task<bool> ReorderAsync(OrganizationId organizationId, IReadOnlyList<Guid> orderedTagIds, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>Gets the tag ids attached to each conversation (missing key = no tags).</summary>
    Task<IReadOnlyDictionary<Guid, IReadOnlyList<Guid>>> GetConversationTagIdsAsync(
        OrganizationId organizationId,
        IReadOnlyList<Guid> conversationIds,
        CancellationToken ct = default);

    /// <summary>Replaces the tag set of a conversation; returns <see langword="false"/> when the conversation or a tag is unknown.</summary>
    Task<bool> SetConversationTagsAsync(
        OrganizationId organizationId,
        Guid conversationId,
        IReadOnlyList<Guid> tagIds,
        MemberId by,
        DateTimeOffset now,
        CancellationToken ct = default);

    /// <summary>
    /// Adds and removes tags on many conversations in one transaction and returns the ids of conversations whose set
    /// actually changed; returns <see langword="null"/> (nothing changed) when a conversation or tag is unknown.
    /// </summary>
    Task<IReadOnlyList<Guid>?> BulkTagAsync(
        OrganizationId organizationId,
        IReadOnlyList<Guid> conversationIds,
        IReadOnlyList<Guid> addTagIds,
        IReadOnlyList<Guid> removeTagIds,
        MemberId by,
        DateTimeOffset now,
        CancellationToken ct = default);
}
