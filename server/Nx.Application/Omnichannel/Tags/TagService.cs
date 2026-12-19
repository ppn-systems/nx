// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Tags;

namespace Nx.Application.Omnichannel.Tags;

/// <summary>
/// Conversation tags. The catalog is managed with <c>omnichannel.conversation.assign</c>; applying or removing tags needs
/// <c>omnichannel.conversation.handle</c> plus visibility of every conversation (bulk changes are all-or-nothing).
/// Tags are never pushed to Zalo. Logs carry ids and counts only.
/// </summary>
public sealed class TagService : ITagService
{
    /// <summary>Maximum active tags per organization.</summary>
    public const int MaxActiveTags = 200;

    /// <summary>Maximum conversations in one bulk operation.</summary>
    public const int MaxBulkConversations = 100;

    /// <summary>Maximum tags added (and, separately, removed) in one bulk operation.</summary>
    public const int MaxBulkTags = 10;

    /// <summary>Maximum tags on one conversation.</summary>
    public const int MaxTagsPerConversation = 50;

    private readonly ITagStore _tags;
    private readonly IConversationStore _conversations;
    private readonly IInboxQueryStore _inbox;
    private readonly IMemberDirectoryReader _members;
    private readonly IOmnichannelRealtimeNotifier _realtime;
    private readonly TimeProvider _time;
    private readonly ILogger<TagService> _logger;

    /// <summary>Initializes a new <see cref="TagService"/>.</summary>
    public TagService(
        ITagStore tags,
        IConversationStore conversations,
        IInboxQueryStore inbox,
        IMemberDirectoryReader members,
        IOmnichannelRealtimeNotifier realtime,
        TimeProvider time,
        ILogger<TagService> logger)
    {
        ArgumentNullException.ThrowIfNull(tags);
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(inbox);
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(realtime);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);

        _tags = tags;
        _conversations = conversations;
        _inbox = inbox;
        _members = members;
        _realtime = realtime;
        _time = time;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<TagListResult> ListAsync(RequestContext context, bool includeArchived, CancellationToken ct = default)
    {
        OpStatus gate = await ConversationAccess.GateAsync(_members, context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new TagListResult(gate, []);
        }

        IReadOnlyList<TagRecord> tags = await _tags.ListAsync(context.OrganizationId, includeArchived, ct).ConfigureAwait(false);
        return new TagListResult(OpStatus.Ok, tags);
    }

    /// <inheritdoc />
    public async Task<TagUpsertOutcome> UpsertAsync(RequestContext context, Guid tagId, string name, uint colorArgb, CancellationToken ct = default)
    {
        OpStatus gate = await ConversationAccess.GateAsync(_members, context, Permissions.OmnichannelConversationAssign, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new TagUpsertOutcome(gate, Guid.Empty);
        }

        string trimmed = (name ?? string.Empty).Trim();
        if (trimmed.Length < QuickReplyTemplateRenderer.TagNameMinLength || trimmed.Length > QuickReplyTemplateRenderer.TagNameMaxLength)
        {
            return new TagUpsertOutcome(OpStatus.Invalid, Guid.Empty);
        }

        TagUpsertResult result = await _tags
            .UpsertAsync(context.OrganizationId, tagId, trimmed, colorArgb, context.MemberId, MaxActiveTags, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);
        OpStatus status = MapStatus(result.Status);
        if (status != OpStatus.Ok || result.Tag is null)
        {
            return new TagUpsertOutcome(status, Guid.Empty);
        }

        await this.PublishCatalogAsync(context.OrganizationId, ct).ConfigureAwait(false);
        return new TagUpsertOutcome(OpStatus.Ok, result.Tag.Id);
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetArchivedAsync(RequestContext context, Guid tagId, bool archived, CancellationToken ct = default)
    {
        OpStatus gate = await ConversationAccess.GateAsync(_members, context, Permissions.OmnichannelConversationAssign, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        OpStatus status = MapStatus(await _tags
            .SetArchivedAsync(context.OrganizationId, tagId, archived, MaxActiveTags, _time.GetUtcNow(), ct)
            .ConfigureAwait(false));
        if (status == OpStatus.Ok)
        {
            await this.PublishCatalogAsync(context.OrganizationId, ct).ConfigureAwait(false);
        }

        return status;
    }

    /// <inheritdoc />
    public async Task<OpStatus> ReorderAsync(RequestContext context, IReadOnlyList<Guid> orderedTagIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(orderedTagIds);

        OpStatus gate = await ConversationAccess.GateAsync(_members, context, Permissions.OmnichannelConversationAssign, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        if (orderedTagIds.Count == 0 || orderedTagIds.Count > 2 * MaxActiveTags || orderedTagIds.Distinct().Count() != orderedTagIds.Count)
        {
            return OpStatus.Invalid;
        }

        if (!await _tags.ReorderAsync(context.OrganizationId, orderedTagIds, _time.GetUtcNow(), ct).ConfigureAwait(false))
        {
            return OpStatus.NotFound;
        }

        await this.PublishCatalogAsync(context.OrganizationId, ct).ConfigureAwait(false);
        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetConversationTagsAsync(
        RequestContext context,
        Guid conversationId,
        IReadOnlyList<Guid> tagIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tagIds);

        OpStatus gate = await ConversationAccess.GateAsync(_members, context, Permissions.OmnichannelConversationHandle, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        if (tagIds.Count > MaxTagsPerConversation || tagIds.Distinct().Count() != tagIds.Count)
        {
            return OpStatus.Invalid;
        }

        if (!await this.AllVisibleAsync(context, [conversationId], ct).ConfigureAwait(false))
        {
            return OpStatus.NotFound;
        }

        IReadOnlyList<TagRecord> catalog = await _tags.ListAsync(context.OrganizationId, true, ct).ConfigureAwait(false);
        IReadOnlyDictionary<Guid, IReadOnlyList<Guid>> current = await _tags
            .GetConversationTagIdsAsync(context.OrganizationId, [conversationId], ct)
            .ConfigureAwait(false);
        HashSet<Guid> attached = current.TryGetValue(conversationId, out IReadOnlyList<Guid>? existing) ? [.. existing] : [];
        for (int i = 0; i < tagIds.Count; i++)
        {
            TagRecord? tag = catalog.FirstOrDefault(t => t.Id == tagIds[i]);
            if (tag is null)
            {
                return OpStatus.NotFound;
            }

            // An archived tag may stay attached but cannot be newly applied.
            if (tag.Archived && !attached.Contains(tag.Id))
            {
                return OpStatus.Invalid;
            }
        }

        if (!await _tags.SetConversationTagsAsync(context.OrganizationId, conversationId, tagIds, context.MemberId, _time.GetUtcNow(), ct).ConfigureAwait(false))
        {
            return OpStatus.NotFound;
        }

        if (!attached.SetEquals(tagIds))
        {
            await this.PublishConversationsAsync(context.OrganizationId, [conversationId], ct).ConfigureAwait(false);
        }

        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<BulkTagOutcome> BulkTagAsync(
        RequestContext context,
        IReadOnlyList<Guid> conversationIds,
        IReadOnlyList<Guid> addTagIds,
        IReadOnlyList<Guid> removeTagIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(conversationIds);
        ArgumentNullException.ThrowIfNull(addTagIds);
        ArgumentNullException.ThrowIfNull(removeTagIds);

        OpStatus gate = await ConversationAccess.GateAsync(_members, context, Permissions.OmnichannelConversationHandle, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new BulkTagOutcome(gate, 0);
        }

        Guid[] conversations = [.. conversationIds.Distinct()];
        Guid[] add = [.. addTagIds.Distinct()];
        Guid[] remove = [.. removeTagIds.Distinct()];
        if (conversations.Length == 0
            || conversations.Length > MaxBulkConversations
            || add.Length > MaxBulkTags
            || remove.Length > MaxBulkTags
            || add.Length + remove.Length == 0
            || add.Intersect(remove).Any())
        {
            return new BulkTagOutcome(OpStatus.Invalid, 0);
        }

        // Fail closed: one invisible or unknown conversation aborts the whole operation.
        if (!await this.AllVisibleAsync(context, conversations, ct).ConfigureAwait(false))
        {
            return new BulkTagOutcome(OpStatus.NotFound, 0);
        }

        IReadOnlyList<TagRecord> catalog = await _tags.ListAsync(context.OrganizationId, true, ct).ConfigureAwait(false);
        for (int i = 0; i < add.Length; i++)
        {
            TagRecord? tag = catalog.FirstOrDefault(t => t.Id == add[i]);
            if (tag is null)
            {
                return new BulkTagOutcome(OpStatus.NotFound, 0);
            }

            if (tag.Archived)
            {
                return new BulkTagOutcome(OpStatus.Invalid, 0);
            }
        }

        IReadOnlyList<Guid>? changed = await _tags
            .BulkTagAsync(context.OrganizationId, conversations, add, remove, context.MemberId, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);
        if (changed is null)
        {
            return new BulkTagOutcome(OpStatus.NotFound, 0);
        }

        _logger.ConversationsTagged(context.OrganizationId.Value, changed.Count);
        await this.PublishConversationsAsync(context.OrganizationId, changed, ct).ConfigureAwait(false);
        return new BulkTagOutcome(OpStatus.Ok, changed.Count);
    }

    private static OpStatus MapStatus(TagWriteStatus status) => status switch
    {
        TagWriteStatus.Ok => OpStatus.Ok,
        TagWriteStatus.NotFound => OpStatus.NotFound,
        TagWriteStatus.Conflict => OpStatus.Conflict,
        TagWriteStatus.LimitReached => OpStatus.Invalid,
        _ => OpStatus.Fault,
    };

    private async Task<bool> AllVisibleAsync(RequestContext context, IReadOnlyList<Guid> conversationIds, CancellationToken ct)
    {
        // Callers pass a de-duplicated list of at most MaxBulkConversations (100) ids. Assigners see every conversation of
        // the organization (applyVisibility: false), but the existence check stays: an unknown id must still win over a tag
        // catalog error (NotFound before Invalid), so it is not delegated to the write statement.
        IReadOnlyList<Guid> visible = await _inbox
            .ListVisibleConversationIdsAsync(
                context.OrganizationId,
                context.MemberId,
                applyVisibility: !context.Permissions.HasPermission(Permissions.OmnichannelConversationAssign),
                conversationIds,
                ct)
            .ConfigureAwait(false);
        return visible.Count == conversationIds.Count;
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Realtime push is best-effort; clients converge through ListTags.")]
    private async Task PublishCatalogAsync(OrganizationId organizationId, CancellationToken ct)
    {
        try
        {
            IReadOnlyList<TagRecord> tags = await _tags.ListAsync(organizationId, true, ct).ConfigureAwait(false);
            await _realtime.PublishTagsChangedAsync(organizationId, tags, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            _logger.PublishFailed(ex, organizationId.Value, Guid.Empty);
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Realtime push is best-effort; clients converge through the sync operations.")]
    private async Task PublishConversationsAsync(OrganizationId organizationId, IReadOnlyList<Guid> conversationIds, CancellationToken ct)
    {
        if (conversationIds.Count == 0)
        {
            return;
        }

        try
        {
            IReadOnlyDictionary<Guid, IReadOnlyList<Guid>> tagIds = await _tags
                .GetConversationTagIdsAsync(organizationId, conversationIds, ct)
                .ConfigureAwait(false);
            for (int i = 0; i < conversationIds.Count; i++)
            {
                ConversationSummary? summary = await _conversations
                    .GetConversationSummaryAsync(organizationId, MemberId.Empty, conversationIds[i], ct)
                    .ConfigureAwait(false);
                if (summary is null)
                {
                    continue;
                }

                IReadOnlyList<Guid> ids = tagIds.TryGetValue(conversationIds[i], out IReadOnlyList<Guid>? found) ? found : [];
                await _realtime.PublishConversationTagsChangedAsync(organizationId, summary, ids, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            _logger.PublishFailed(ex, organizationId.Value, conversationIds[0]);
        }
    }
}
