// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Omnichannel.QuickReplies;

namespace Nx.Server.TestDoubles.Omnichannel;

/// <summary>
/// In-memory <see cref="IQuickReplyStore"/>: organization-isolated, personal rows visible only to their owner,
/// unique shortcut per scope.
/// </summary>
public sealed class InMemoryQuickReplyStore : IQuickReplyStore
{
    private readonly System.Threading.Lock _gate = new();
    private readonly Dictionary<(OrganizationId OrganizationId, Guid Id), QuickReplyRecord> _replies = [];
    private readonly IIdentityAuditWriter? _audit;

    /// <summary>Initializes a new <see cref="InMemoryQuickReplyStore"/>.</summary>
    public InMemoryQuickReplyStore(IIdentityAuditWriter? audit = null) => _audit = audit;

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
        AuditLogEntry? audit = null,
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
            bool changed = creating || !HasSameContent(_replies[(organizationId, stored.Id)], quickReply);
            _replies[(organizationId, stored.Id)] = stored;
            if (changed && audit is not null)
            {
                _ = _audit?.AppendAsync(organizationId, audit with { TargetId = stored.Id }, ct);
            }

            return Task.FromResult(new QuickReplyUpsertResult(QuickReplyWriteStatus.Ok, stored));
        }
    }

    public Task<bool> DeleteAsync(OrganizationId organizationId, Guid quickReplyId, AuditLogEntry? audit = null, CancellationToken ct = default)
    {
        lock (_gate)
        {
            bool removed = _replies.Remove((organizationId, quickReplyId));
            if (removed && audit is not null)
            {
                _ = _audit?.AppendAsync(organizationId, audit with { TargetId = quickReplyId }, ct);
            }

            return Task.FromResult(removed);
        }
    }

    private static bool HasSameContent(QuickReplyRecord current, QuickReplyRecord next)
        => current.Shortcut == next.Shortcut
            && current.Title == next.Title
            && current.Body == next.Body
            && current.AttachmentObjectIds.SequenceEqual(next.AttachmentObjectIds)
            && current.SendImmediately == next.SendImmediately
            && current.SortOrder == next.SortOrder;
}
