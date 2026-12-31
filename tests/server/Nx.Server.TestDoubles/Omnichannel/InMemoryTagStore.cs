// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Omnichannel.Tags;

namespace Nx.Server.TestDoubles.Omnichannel;

/// <summary>
/// In-memory <see cref="ITagStore"/> over an <see cref="InMemoryOmnichannelStore"/>. Folds names like the
/// PostgreSQL generated column (<c>lower(unaccent(name))</c>) and applies bulk changes atomically under one lock.
/// </summary>
public sealed class InMemoryTagStore : ITagStore
{
    private readonly System.Threading.Lock _gate = new();
    private readonly IIdentityAuditWriter? _audit;
    private readonly InMemoryOmnichannelStore _conversations;
    private readonly Dictionary<(OrganizationId OrganizationId, Guid TagId), TagRecord> _tags = [];
    private readonly Dictionary<(OrganizationId OrganizationId, Guid ConversationId), List<Guid>> _attached = [];

    /// <summary>Initializes a new <see cref="InMemoryTagStore"/>.</summary>
    public InMemoryTagStore(InMemoryOmnichannelStore conversations, IIdentityAuditWriter? audit = null)
    {
        _audit = audit;
        ArgumentNullException.ThrowIfNull(conversations);
        _conversations = conversations;
    }

    /// <summary>Folds a name the way the database does: lower-case with diacritics removed.</summary>
    public static string Fold(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        string decomposed = name.Replace('đ', 'd').Replace('Đ', 'D').Normalize(NormalizationForm.FormD);
        StringBuilder builder = new(decomposed.Length);
        foreach (char c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                _ = builder.Append(c);
            }
        }

        return builder.ToString().ToLowerInvariant();
    }

    public Task<IReadOnlyList<TagRecord>> ListAsync(OrganizationId organizationId, bool includeArchived, CancellationToken ct = default)
    {
        lock (_gate)
        {
            IReadOnlyList<TagRecord> result = [.. _tags
                .Where(p => p.Key.OrganizationId == organizationId && (includeArchived || !p.Value.Archived))
                .Select(static p => p.Value)
                .OrderBy(static t => t.Archived)
                .ThenBy(static t => t.SortOrder)
                .ThenBy(static t => Fold(t.Name), StringComparer.Ordinal)];
            return Task.FromResult(result);
        }
    }

    public Task<TagUpsertResult> UpsertAsync(
        OrganizationId organizationId,
        Guid tagId,
        string name,
        uint colorArgb,
        MemberId by,
        int maxActive,
        DateTimeOffset now,
        AuditLogEntry? audit = null,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            string folded = Fold(name);
            if (tagId == Guid.Empty)
            {
                if (this.Active(organizationId).Count() >= maxActive)
                {
                    return Task.FromResult(new TagUpsertResult(TagWriteStatus.LimitReached, null));
                }

                if (this.Active(organizationId).Any(t => Fold(t.Name) == folded))
                {
                    return Task.FromResult(new TagUpsertResult(TagWriteStatus.Conflict, null));
                }

                int next = this.Organization(organizationId).Select(static t => t.SortOrder + 1).DefaultIfEmpty(0).Max();
                TagRecord created = new()
                {
                    Id = Guid.CreateVersion7(),
                    Name = name,
                    ColorArgb = colorArgb,
                    SortOrder = next,
                    CreatedAt = now,
                    UpdatedAt = now,
                };
                _tags[(organizationId, created.Id)] = created;
                this.WriteAudit(organizationId, audit, created.Id);
                return Task.FromResult(new TagUpsertResult(TagWriteStatus.Ok, created));
            }

            if (!_tags.TryGetValue((organizationId, tagId), out TagRecord? existing))
            {
                return Task.FromResult(new TagUpsertResult(TagWriteStatus.NotFound, null));
            }

            if (!existing.Archived && this.Active(organizationId).Any(t => t.Id != tagId && Fold(t.Name) == folded))
            {
                return Task.FromResult(new TagUpsertResult(TagWriteStatus.Conflict, null));
            }

            TagRecord updated = existing with { Name = name, ColorArgb = colorArgb, UpdatedAt = now };
            _tags[(organizationId, tagId)] = updated;
            if (existing.Name != name || existing.ColorArgb != colorArgb)
            {
                this.WriteAudit(organizationId, audit, tagId);
            }

            return Task.FromResult(new TagUpsertResult(TagWriteStatus.Ok, updated));
        }
    }

    public Task<TagWriteStatus> SetArchivedAsync(
        OrganizationId organizationId,
        Guid tagId,
        bool archived,
        int maxActive,
        DateTimeOffset now,
        AuditLogEntry? audit = null,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (!_tags.TryGetValue((organizationId, tagId), out TagRecord? existing))
            {
                return Task.FromResult(TagWriteStatus.NotFound);
            }

            if (existing.Archived == archived)
            {
                return Task.FromResult(TagWriteStatus.Ok);
            }

            if (!archived)
            {
                if (this.Active(organizationId).Count() >= maxActive)
                {
                    return Task.FromResult(TagWriteStatus.LimitReached);
                }

                if (this.Active(organizationId).Any(t => Fold(t.Name) == Fold(existing.Name)))
                {
                    return Task.FromResult(TagWriteStatus.Conflict);
                }
            }

            _tags[(organizationId, tagId)] = existing with { Archived = archived, UpdatedAt = now };
            this.WriteAudit(organizationId, audit, tagId);
            return Task.FromResult(TagWriteStatus.Ok);
        }
    }

    public Task<IReadOnlyDictionary<Guid, IReadOnlyList<Guid>>> GetConversationTagIdsAsync(
        OrganizationId organizationId,
        IReadOnlyList<Guid> conversationIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(conversationIds);
        lock (_gate)
        {
            Dictionary<Guid, IReadOnlyList<Guid>> result = [];
            foreach (Guid id in conversationIds)
            {
                if (_attached.TryGetValue((organizationId, id), out List<Guid>? list) && list.Count > 0)
                {
                    result[id] = [.. list];
                }
            }

            return Task.FromResult<IReadOnlyDictionary<Guid, IReadOnlyList<Guid>>>(result);
        }
    }

    public async Task<TagAssignmentResult> SetConversationTagsAsync(
        OrganizationId organizationId,
        Guid conversationId,
        IReadOnlyList<Guid> tagIds,
        MemberId by,
        int maxPerConversation,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        bool conversationExists = await _conversations.GetConversationAsync(organizationId, conversationId, ct).ConfigureAwait(false) is not null;
        lock (_gate)
        {
            Guid[] distinct = [.. tagIds.Distinct()];
            if (!conversationExists || distinct.Any(id => !_tags.ContainsKey((organizationId, id))))
            {
                return new TagAssignmentResult(TagWriteStatus.NotFound, []);
            }

            List<Guid> before = _attached.TryGetValue((organizationId, conversationId), out List<Guid>? found) ? found : [];
            List<Guid> after = [.. before.Where(id => distinct.Contains(id) || _tags[(organizationId, id)].Archived)];
            Guid[] added = [.. distinct.Where(id => !after.Contains(id))];
            if (added.Any(id => _tags[(organizationId, id)].Archived))
            {
                return new TagAssignmentResult(TagWriteStatus.NotFound, []);
            }

            bool removed = after.Count != before.Count;
            after.AddRange(added);
            if (added.Length > 0 && after.Count > maxPerConversation)
            {
                return new TagAssignmentResult(TagWriteStatus.LimitReached, []);
            }

            _attached[(organizationId, conversationId)] = after;
            return new TagAssignmentResult(TagWriteStatus.Ok, removed || added.Length > 0 ? [conversationId] : []);
        }
    }

    public async Task<TagAssignmentResult> BulkTagAsync(
        OrganizationId organizationId,
        IReadOnlyList<Guid> conversationIds,
        IReadOnlyList<Guid> addTagIds,
        IReadOnlyList<Guid> removeTagIds,
        MemberId by,
        int maxPerConversation,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        List<Guid> existing = [];
        foreach (Guid id in conversationIds.Distinct())
        {
            if (await _conversations.GetConversationAsync(organizationId, id, ct).ConfigureAwait(false) is not null)
            {
                existing.Add(id);
            }
        }

        lock (_gate)
        {
            Guid[] conversations = [.. conversationIds.Distinct()];
            if (existing.Count != conversations.Length
                || addTagIds.Concat(removeTagIds).Any(id => !_tags.ContainsKey((organizationId, id))))
            {
                return new TagAssignmentResult(TagWriteStatus.NotFound, []);
            }

            List<Guid> changed = [];
            Dictionary<Guid, List<Guid>> staged = [];
            foreach (Guid conversationId in conversations)
            {
                List<Guid> list = _attached.TryGetValue((organizationId, conversationId), out List<Guid>? found) ? [.. found] : [];
                bool removed = list.RemoveAll(id => removeTagIds.Contains(id)) > 0;
                Guid[] added = [.. addTagIds.Distinct().Where(id => !list.Contains(id))];
                if (added.Any(id => _tags[(organizationId, id)].Archived))
                {
                    return new TagAssignmentResult(TagWriteStatus.NotFound, []);
                }

                list.AddRange(added);
                if (added.Length > 0 && list.Count > maxPerConversation)
                {
                    return new TagAssignmentResult(TagWriteStatus.LimitReached, []);
                }

                if (removed || added.Length > 0)
                {
                    staged[conversationId] = list;
                    changed.Add(conversationId);
                }
            }

            foreach ((Guid conversationId, List<Guid> list) in staged)
            {
                _attached[(organizationId, conversationId)] = list;
            }

            return new TagAssignmentResult(TagWriteStatus.Ok, changed);
        }
    }

    private void WriteAudit(OrganizationId organizationId, AuditLogEntry? audit, Guid tagId)
    {
        if (audit is not null)
        {
            _ = _audit?.AppendAsync(organizationId, audit with { TargetId = tagId });
        }
    }

    private IEnumerable<TagRecord> Organization(OrganizationId organizationId)
        => _tags.Where(p => p.Key.OrganizationId == organizationId).Select(static p => p.Value);

    private IEnumerable<TagRecord> Active(OrganizationId organizationId)
        => this.Organization(organizationId).Where(static t => !t.Archived);
}
