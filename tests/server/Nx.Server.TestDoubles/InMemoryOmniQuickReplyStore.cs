// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.QuickReplies;

namespace Nx.Server.TestDoubles;

/// <summary>
/// In-memory <see cref="IOmniQuickReplyStore"/>: organization-isolated, personal rows visible only to their owner,
/// unique shortcut per scope, topic delete nulls <c>TopicId</c> like the PostgreSQL store.
/// </summary>
public sealed class InMemoryOmniQuickReplyStore : IOmniQuickReplyStore
{
    private readonly System.Threading.Lock _gate = new();
    private readonly Dictionary<(OrganizationId OrgId, Guid Id), OmniQuickReplyRecord> _replies = [];
    private readonly Dictionary<(OrganizationId OrgId, Guid Id), OmniQuickReplyTopicRecord> _topics = [];

    public Task<IReadOnlyList<OmniQuickReplyTopicRecord>> ListTopicsAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            IReadOnlyList<OmniQuickReplyTopicRecord> result = [.. _topics
                .Where(p => p.Key.OrgId == organizationId)
                .Select(static p => p.Value)
                .OrderBy(static t => t.SortOrder)
                .ThenBy(static t => t.Name, StringComparer.Ordinal)];
            return Task.FromResult(result);
        }
    }

    public Task<IReadOnlyList<OmniQuickReplyRecord>> ListVisibleAsync(OrganizationId organizationId, MemberId caller, CancellationToken ct = default)
    {
        lock (_gate)
        {
            IReadOnlyList<OmniQuickReplyRecord> result = [.. _replies
                .Where(p => p.Key.OrgId == organizationId)
                .Select(static p => p.Value)
                .Where(r => r.Scope == QuickReplyScope.Organization || r.OwnerMemberId == caller.Value)
                .OrderBy(static r => r.Scope)
                .ThenBy(static r => r.SortOrder)
                .ThenBy(static r => r.Shortcut, StringComparer.Ordinal)];
            return Task.FromResult(result);
        }
    }

    public Task<OmniQuickReplyRecord?> GetAsync(OrganizationId organizationId, Guid quickReplyId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult(_replies.GetValueOrDefault((organizationId, quickReplyId)));
        }
    }

    public Task<OmniQuickReplyUpsertResult> UpsertAsync(
        OrganizationId organizationId,
        OmniQuickReplyRecord quickReply,
        MemberId by,
        int maxOrganization,
        int maxPersonal,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(quickReply);
        lock (_gate)
        {
            bool personal = quickReply.Scope == QuickReplyScope.Personal;
            bool creating = quickReply.Id == Guid.Empty;
            if (!creating && !_replies.ContainsKey((organizationId, quickReply.Id)))
            {
                return Task.FromResult(new OmniQuickReplyUpsertResult(OmniQuickReplyWriteStatus.NotFound, null));
            }

            IEnumerable<OmniQuickReplyRecord> sameScope = _replies
                .Where(p => p.Key.OrgId == organizationId)
                .Select(static p => p.Value)
                .Where(r => r.Scope == quickReply.Scope && (!personal || r.OwnerMemberId == quickReply.OwnerMemberId));
            if (sameScope.Any(r => r.Id != quickReply.Id && r.Shortcut == quickReply.Shortcut))
            {
                return Task.FromResult(new OmniQuickReplyUpsertResult(OmniQuickReplyWriteStatus.Conflict, null));
            }

            if (creating && sameScope.Count() >= (personal ? maxPersonal : maxOrganization))
            {
                return Task.FromResult(new OmniQuickReplyUpsertResult(OmniQuickReplyWriteStatus.LimitReached, null));
            }

            OmniQuickReplyRecord stored = quickReply with
            {
                Id = creating ? Guid.CreateVersion7() : quickReply.Id,
                UpdatedAt = now,
            };
            _replies[(organizationId, stored.Id)] = stored;
            return Task.FromResult(new OmniQuickReplyUpsertResult(OmniQuickReplyWriteStatus.Ok, stored));
        }
    }

    public Task<bool> DeleteAsync(OrganizationId organizationId, Guid quickReplyId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult(_replies.Remove((organizationId, quickReplyId)));
        }
    }

    public Task<OmniQuickReplyTopicRecord?> GetTopicAsync(OrganizationId organizationId, Guid topicId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult(_topics.GetValueOrDefault((organizationId, topicId)));
        }
    }

    public Task<OmniQuickReplyTopicRecord> UpsertTopicAsync(
        OrganizationId organizationId,
        OmniQuickReplyTopicRecord topic,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(topic);
        lock (_gate)
        {
            OmniQuickReplyTopicRecord stored = topic with { Id = topic.Id == Guid.Empty ? Guid.CreateVersion7() : topic.Id };
            _topics[(organizationId, stored.Id)] = stored;
            return Task.FromResult(stored);
        }
    }

    public Task<bool> DeleteTopicAsync(OrganizationId organizationId, Guid topicId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            foreach (KeyValuePair<(OrganizationId OrgId, Guid Id), OmniQuickReplyRecord> pair in _replies.Where(p => p.Key.OrgId == organizationId && p.Value.TopicId == topicId).ToList())
            {
                _replies[pair.Key] = pair.Value with { TopicId = null };
            }

            return Task.FromResult(_topics.Remove((organizationId, topicId)));
        }
    }
}
