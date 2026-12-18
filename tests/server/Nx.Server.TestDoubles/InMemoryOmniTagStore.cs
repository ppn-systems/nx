// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Tags;

namespace Nx.Server.TestDoubles;

/// <summary>
/// In-memory <see cref="IOmniTagStore"/> over an <see cref="InMemoryOmnichannelStore"/>. Folds names like the
/// PostgreSQL generated column (<c>lower(unaccent(name))</c>) and applies bulk changes atomically under one lock.
/// </summary>
public sealed class InMemoryOmniTagStore : IOmniTagStore
{
    private readonly System.Threading.Lock _gate = new();
    private readonly InMemoryOmnichannelStore _conversations;
    private readonly Dictionary<(OrganizationId OrgId, Guid TagId), OmniTagRecord> _tags = [];
    private readonly Dictionary<(OrganizationId OrgId, Guid ConversationId), List<Guid>> _attached = [];

    /// <summary>Initializes a new <see cref="InMemoryOmniTagStore"/>.</summary>
    public InMemoryOmniTagStore(InMemoryOmnichannelStore conversations)
    {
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

    public Task<IReadOnlyList<OmniTagRecord>> ListAsync(OrganizationId organizationId, bool includeArchived, CancellationToken ct = default)
    {
        lock (_gate)
        {
            IReadOnlyList<OmniTagRecord> result = [.. _tags
                .Where(p => p.Key.OrgId == organizationId && (includeArchived || !p.Value.Archived))
                .Select(static p => p.Value)
                .OrderBy(static t => t.Archived)
                .ThenBy(static t => t.SortOrder)
                .ThenBy(static t => Fold(t.Name), StringComparer.Ordinal)];
            return Task.FromResult(result);
        }
    }

    public Task<OmniTagUpsertResult> UpsertAsync(
        OrganizationId organizationId,
        Guid tagId,
        string name,
        uint colorArgb,
        MemberId by,
        int maxActive,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            string folded = Fold(name);
            if (tagId == Guid.Empty)
            {
                if (this.Active(organizationId).Count() >= maxActive)
                {
                    return Task.FromResult(new OmniTagUpsertResult(OmniTagWriteStatus.LimitReached, null));
                }

                if (this.Active(organizationId).Any(t => Fold(t.Name) == folded))
                {
                    return Task.FromResult(new OmniTagUpsertResult(OmniTagWriteStatus.Conflict, null));
                }

                int next = this.Org(organizationId).Select(static t => t.SortOrder + 1).DefaultIfEmpty(0).Max();
                OmniTagRecord created = new()
                {
                    Id = Guid.CreateVersion7(),
                    Name = name,
                    ColorArgb = colorArgb,
                    SortOrder = next,
                    CreatedAt = now,
                    UpdatedAt = now,
                };
                _tags[(organizationId, created.Id)] = created;
                return Task.FromResult(new OmniTagUpsertResult(OmniTagWriteStatus.Ok, created));
            }

            if (!_tags.TryGetValue((organizationId, tagId), out OmniTagRecord? existing))
            {
                return Task.FromResult(new OmniTagUpsertResult(OmniTagWriteStatus.NotFound, null));
            }

            if (!existing.Archived && this.Active(organizationId).Any(t => t.Id != tagId && Fold(t.Name) == folded))
            {
                return Task.FromResult(new OmniTagUpsertResult(OmniTagWriteStatus.Conflict, null));
            }

            OmniTagRecord updated = existing with { Name = name, ColorArgb = colorArgb, UpdatedAt = now };
            _tags[(organizationId, tagId)] = updated;
            return Task.FromResult(new OmniTagUpsertResult(OmniTagWriteStatus.Ok, updated));
        }
    }

    public Task<OmniTagWriteStatus> SetArchivedAsync(
        OrganizationId organizationId,
        Guid tagId,
        bool archived,
        int maxActive,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (!_tags.TryGetValue((organizationId, tagId), out OmniTagRecord? existing))
            {
                return Task.FromResult(OmniTagWriteStatus.NotFound);
            }

            if (existing.Archived == archived)
            {
                return Task.FromResult(OmniTagWriteStatus.Ok);
            }

            if (!archived)
            {
                if (this.Active(organizationId).Count() >= maxActive)
                {
                    return Task.FromResult(OmniTagWriteStatus.LimitReached);
                }

                if (this.Active(organizationId).Any(t => Fold(t.Name) == Fold(existing.Name)))
                {
                    return Task.FromResult(OmniTagWriteStatus.Conflict);
                }
            }

            _tags[(organizationId, tagId)] = existing with { Archived = archived, UpdatedAt = now };
            return Task.FromResult(OmniTagWriteStatus.Ok);
        }
    }

    public Task<bool> ReorderAsync(OrganizationId organizationId, IReadOnlyList<Guid> orderedTagIds, DateTimeOffset now, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(orderedTagIds);
        lock (_gate)
        {
            if (orderedTagIds.Any(id => !_tags.ContainsKey((organizationId, id))))
            {
                return Task.FromResult(false);
            }

            for (int i = 0; i < orderedTagIds.Count; i++)
            {
                _tags[(organizationId, orderedTagIds[i])] = _tags[(organizationId, orderedTagIds[i])] with { SortOrder = i, UpdatedAt = now };
            }

            return Task.FromResult(true);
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

    public async Task<bool> SetConversationTagsAsync(
        OrganizationId organizationId,
        Guid conversationId,
        IReadOnlyList<Guid> tagIds,
        MemberId by,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        bool conversationExists = await _conversations.GetConversationAsync(organizationId, conversationId, ct).ConfigureAwait(false) is not null;
        lock (_gate)
        {
            Guid[] distinct = [.. tagIds.Distinct()];
            if (!conversationExists || distinct.Any(id => !_tags.ContainsKey((organizationId, id))))
            {
                return false;
            }

            _attached[(organizationId, conversationId)] = [.. distinct];
            return true;
        }
    }

    public async Task<IReadOnlyList<Guid>?> BulkTagAsync(
        OrganizationId organizationId,
        IReadOnlyList<Guid> conversationIds,
        IReadOnlyList<Guid> addTagIds,
        IReadOnlyList<Guid> removeTagIds,
        MemberId by,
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
                return null;
            }

            List<Guid> changed = [];
            foreach (Guid conversationId in conversations)
            {
                if (!_attached.TryGetValue((organizationId, conversationId), out List<Guid>? list))
                {
                    list = [];
                    _attached[(organizationId, conversationId)] = list;
                }

                bool modified = list.RemoveAll(id => removeTagIds.Contains(id)) > 0;
                foreach (Guid add in addTagIds.Distinct())
                {
                    if (!list.Contains(add))
                    {
                        list.Add(add);
                        modified = true;
                    }
                }

                if (modified)
                {
                    changed.Add(conversationId);
                }
            }

            return changed;
        }
    }

    private IEnumerable<OmniTagRecord> Org(OrganizationId organizationId)
        => _tags.Where(p => p.Key.OrgId == organizationId).Select(static p => p.Value);

    private IEnumerable<OmniTagRecord> Active(OrganizationId organizationId)
        => this.Org(organizationId).Where(static t => !t.Archived);
}
