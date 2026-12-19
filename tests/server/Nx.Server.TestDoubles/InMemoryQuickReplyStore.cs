// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.QuickReplies;

namespace Nx.Server.TestDoubles;

/// <summary>
/// In-memory <see cref="IQuickReplyStore"/>: organization-isolated, personal rows visible only to their owner,
/// unique shortcut per scope, topic delete nulls <c>TopicId</c> like the PostgreSQL store.
/// </summary>
public sealed class InMemoryQuickReplyStore : IQuickReplyStore
{
    private readonly System.Threading.Lock _gate = new();
    private readonly Dictionary<(OrganizationId OrganizationId, Guid Id), QuickReplyRecord> _replies = [];
    private readonly Dictionary<(OrganizationId OrganizationId, Guid Id), QuickReplyTopicRecord> _topics = [];

    public Task<IReadOnlyList<QuickReplyTopicRecord>> ListTopicsAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            IReadOnlyList<QuickReplyTopicRecord> result = [.. _topics
                .Where(p => p.Key.OrganizationId == organizationId)
                .Select(static p => p.Value)
                .OrderBy(static t => t.SortOrder)
                .ThenBy(static t => t.Name, StringComparer.Ordinal)];
            return Task.FromResult(result);
        }
    }

    public Task<IReadOnlyList<QuickReplyRecord>> ListVisibleAsync(OrganizationId organizationId, MemberId caller, CancellationToken ct = default)
    {
        lock (_gate)
        {
            IReadOnlyList<QuickReplyRecord> result = [.. _replies
                .Where(p => p.Key.OrganizationId == organizationId)
                .Select(static p => p.Value)
                .Where(r => r.Scope == QuickReplyScope.Organization || r.OwnerMemberId == caller.Value)
                .OrderBy(static r => r.Scope)
                .ThenBy(static r => r.SortOrder)
                .ThenBy(static r => r.Shortcut, StringComparer.Ordinal)];
            return Task.FromResult(result);
        }
    }

    public Task<QuickReplyRecord?> GetAsync(OrganizationId organizationId, Guid quickReplyId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult(_replies.GetValueOrDefault((organizationId, quickReplyId)));
        }
    }

    public Task<QuickReplyUpsertResult> UpsertAsync(
        OrganizationId organizationId,
        QuickReplyRecord quickReply,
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
                return Task.FromResult(new QuickReplyUpsertResult(QuickReplyWriteStatus.NotFound, null));
            }

            IEnumerable<QuickReplyRecord> sameScope = _replies
                .Where(p => p.Key.OrganizationId == organizationId)
                .Select(static p => p.Value)
                .Where(r => r.Scope == quickReply.Scope && (!personal || r.OwnerMemberId == quickReply.OwnerMemberId));
            if (sameScope.Any(r => r.Id != quickReply.Id && r.Shortcut == quickReply.Shortcut))
            {
                return Task.FromResult(new QuickReplyUpsertResult(QuickReplyWriteStatus.Conflict, null));
            }

            if (creating && sameScope.Count() >= (personal ? maxPersonal : maxOrganization))
            {
                return Task.FromResult(new QuickReplyUpsertResult(QuickReplyWriteStatus.LimitReached, null));
            }

            QuickReplyRecord stored = quickReply with
            {
                Id = creating ? Guid.CreateVersion7() : quickReply.Id,
                UpdatedAt = now,
            };
            _replies[(organizationId, stored.Id)] = stored;
            return Task.FromResult(new QuickReplyUpsertResult(QuickReplyWriteStatus.Ok, stored));
        }
    }

    public Task<bool> DeleteAsync(OrganizationId organizationId, Guid quickReplyId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult(_replies.Remove((organizationId, quickReplyId)));
        }
    }

    public Task<QuickReplyTopicRecord?> GetTopicAsync(OrganizationId organizationId, Guid topicId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult(_topics.GetValueOrDefault((organizationId, topicId)));
        }
    }

    public Task<QuickReplyTopicRecord> UpsertTopicAsync(
        OrganizationId organizationId,
        QuickReplyTopicRecord topic,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(topic);
        lock (_gate)
        {
            QuickReplyTopicRecord stored = topic with { Id = topic.Id == Guid.Empty ? Guid.CreateVersion7() : topic.Id };
            _topics[(organizationId, stored.Id)] = stored;
            return Task.FromResult(stored);
        }
    }

    public Task<bool> DeleteTopicAsync(OrganizationId organizationId, Guid topicId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            foreach (KeyValuePair<(OrganizationId OrganizationId, Guid Id), QuickReplyRecord> pair in _replies.Where(p => p.Key.OrganizationId == organizationId && p.Value.TopicId == topicId).ToList())
            {
                _replies[pair.Key] = pair.Value with { TopicId = null };
            }

            return Task.FromResult(_topics.Remove((organizationId, topicId)));
        }
    }
}
