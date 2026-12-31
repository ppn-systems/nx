// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Omnichannel.Tags;

namespace Nx.Abstractions.Persistence.Omnichannel;

/// <summary>Result of attaching or removing conversation tags.</summary>
/// <param name="Status">
/// <see cref="TagWriteStatus.Ok"/>, <see cref="TagWriteStatus.NotFound"/> for an unknown conversation or tag, or
/// <see cref="TagWriteStatus.LimitReached"/> when a conversation would hold too many tags. Only an Ok write is stored.
/// </param>
/// <param name="Changed">Conversations whose stored tag set changed; empty unless the status is Ok.</param>
public readonly record struct TagAssignmentResult(TagWriteStatus Status, IReadOnlyList<Guid> Changed);

/// <summary>
/// Persistence for the organization tag catalog and the conversation-tag join table.
/// Every operation is scoped by <see cref="OrganizationId"/> (fail-closed).
/// </summary>
public interface ITagStore
{
    /// <summary>Lists tags ordered by <c>sort_order</c>, then name.</summary>
    Task<IReadOnlyList<TagRecord>> ListAsync(OrganizationId organizationId, bool includeArchived, CancellationToken ct = default);

    /// <summary>
    /// Creates a tag (<paramref name="tagId"/> unknown) or renames/recolors one. Conflicts on the folded name among
    /// active tags and enforces <paramref name="maxActive"/> when a new active tag is added. <paramref name="audit"/>
    /// is written in the same transaction, targeting the tag, unless an existing tag already had these values.
    /// </summary>
    Task<TagUpsertResult> UpsertAsync(
        OrganizationId organizationId,
        Guid tagId,
        string name,
        uint colorArgb,
        MemberId by,
        int maxActive,
        DateTimeOffset now,
        AuditLogEntry? audit = null,
        CancellationToken ct = default);

    /// <summary>
    /// Archives or restores a tag. Restoring can conflict on the folded name or exceed <paramref name="maxActive"/>.
    /// <paramref name="audit"/> is written in the same transaction only when the archived flag changes.
    /// </summary>
    Task<TagWriteStatus> SetArchivedAsync(
        OrganizationId organizationId,
        Guid tagId,
        bool archived,
        int maxActive,
        DateTimeOffset now,
        AuditLogEntry? audit = null,
        CancellationToken ct = default);

    /// <summary>Gets the tag ids attached to each conversation (missing key = no tags).</summary>
    Task<IReadOnlyDictionary<Guid, IReadOnlyList<Guid>>> GetConversationTagIdsAsync(
        OrganizationId organizationId,
        IReadOnlyList<Guid> conversationIds,
        CancellationToken ct = default);

    /// <summary>
    /// Replaces the active tags of a conversation. An attached tag that is archived when the write runs stays attached,
    /// whether or not it is in <paramref name="tagIds"/>, and counts towards <paramref name="maxPerConversation"/>.
    /// </summary>
    Task<TagAssignmentResult> SetConversationTagsAsync(
        OrganizationId organizationId,
        Guid conversationId,
        IReadOnlyList<Guid> tagIds,
        MemberId by,
        int maxPerConversation,
        DateTimeOffset now,
        CancellationToken ct = default);

    /// <summary>
    /// Adds and removes tags on many conversations in one transaction. Removal takes archived tags off too; a tag that is
    /// archived when the write runs is not added. Nothing is stored when a conversation or tag is unknown, when an added
    /// tag is archived and not already on every conversation, or when an added tag would leave a conversation with more than
    /// <paramref name="maxPerConversation"/> tags.
    /// </summary>
    Task<TagAssignmentResult> BulkTagAsync(
        OrganizationId organizationId,
        IReadOnlyList<Guid> conversationIds,
        IReadOnlyList<Guid> addTagIds,
        IReadOnlyList<Guid> removeTagIds,
        MemberId by,
        int maxPerConversation,
        DateTimeOffset now,
        CancellationToken ct = default);
}
