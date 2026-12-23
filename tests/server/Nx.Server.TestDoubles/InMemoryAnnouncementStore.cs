// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Identity;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Server.TestDoubles;

/// <summary>In-memory <see cref="IAnnouncementStore"/> with the limit, state and handled-once rules of the PostgreSQL store.</summary>
public sealed class InMemoryAnnouncementStore : IAnnouncementStore
{
    private readonly System.Threading.Lock _gate = new();
    private readonly List<Row> _rows = [];
    private readonly HashSet<(OrganizationId OrganizationId, Guid Id, MemberId Member)> _receipts = [];

    /// <inheritdoc />
    public Task<IReadOnlyList<MemberAnnouncement>> ListActiveAsync(OrganizationId organizationId, MemberId memberId, DateTimeOffset now, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<MemberAnnouncement>>(
            [
                .. _rows.Where(r => r.OrganizationId == organizationId && IsActive(r, now))
                    .OrderByDescending(static r => r.Content.Level).ThenByDescending(static r => r.Content.StartsAt)
                    .Select(r => new MemberAnnouncement(r.Id, r.Content, _receipts.Contains((organizationId, r.Id, memberId)))),
            ]);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ManagedAnnouncement>> ListAsync(OrganizationId organizationId, DateTimeOffset? beforeEndsAt, Guid beforeId, int limit, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<ManagedAnnouncement>>(
            [
                .. _rows.Where(r => r.OrganizationId == organizationId)
                    .Where(r => beforeEndsAt is not { } before || r.Content.EndsAt < before || (r.Content.EndsAt == before && r.Id.CompareTo(beforeId) < 0))
                    .OrderByDescending(static r => r.Content.EndsAt).ThenByDescending(static r => r.Id)
                    .Take(limit)
                    .Select(r => new ManagedAnnouncement(
                        r.Id, r.Content, r.WithdrawnAt, r.Author, "Author", false,
                        _receipts.Count(c => c.OrganizationId == organizationId && c.Id == r.Id),
                        r.UpdatedAt)),
            ]);
        }
    }

    /// <inheritdoc />
    public Task<OpStatus> CreateAsync(OrganizationId organizationId, MemberId actorId, AnnouncementDraft draft, DateTimeOffset now, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        lock (_gate)
        {
            Guid id = Guid.CreateVersion7();
            if (this.Exceeds(organizationId, id, draft))
            {
                return Task.FromResult(OpStatus.Conflict);
            }

            _rows.Add(new Row { OrganizationId = organizationId, Id = id, Author = actorId, Content = draft, UpdatedAt = now });
            return Task.FromResult(OpStatus.Ok);
        }
    }

    /// <inheritdoc />
    public Task<OpStatus> UpdatePlannedAsync(OrganizationId organizationId, MemberId actorId, Guid announcementId, AnnouncementDraft draft, DateTimeOffset seenUpdatedAt, DateTimeOffset now, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        lock (_gate)
        {
            Row? row = this.Find(organizationId, announcementId);
            OpStatus status = row is null ? OpStatus.NotFound
                : row.WithdrawnAt is not null || row.Started || row.Content.StartsAt <= now
                    || row.UpdatedAt.ToUnixTimeMilliseconds() != seenUpdatedAt.ToUnixTimeMilliseconds() ? OpStatus.Stale
                : this.Exceeds(organizationId, announcementId, draft) ? OpStatus.Conflict
                : OpStatus.Ok;
            if (status == OpStatus.Ok)
            {
                row!.Content = draft;
                row.UpdatedAt = now > row.UpdatedAt.AddMilliseconds(1) ? now : row.UpdatedAt.AddMilliseconds(1);
            }

            return Task.FromResult(status);
        }
    }

    /// <inheritdoc />
    public Task<OpStatus> EndAsync(OrganizationId organizationId, MemberId actorId, Guid announcementId, DateTimeOffset now, CancellationToken ct = default)
    {
        lock (_gate)
        {
            Row? row = this.Find(organizationId, announcementId);
            if (row is null)
            {
                return Task.FromResult(OpStatus.NotFound);
            }

            if (!IsActive(row, now))
            {
                return Task.FromResult(OpStatus.Stale);
            }

            row.Content = row.Content with { EndsAt = now };
            row.Finished = true;
            return Task.FromResult(OpStatus.Ok);
        }
    }

    /// <inheritdoc />
    public Task<OpStatus> WithdrawAsync(OrganizationId organizationId, MemberId actorId, Guid announcementId, DateTimeOffset now, CancellationToken ct = default)
    {
        lock (_gate)
        {
            Row? row = this.Find(organizationId, announcementId);
            if (row is null)
            {
                return Task.FromResult(OpStatus.NotFound);
            }

            if (row.WithdrawnAt is not null || row.Content.EndsAt <= now)
            {
                return Task.FromResult(OpStatus.Stale);
            }

            row.WithdrawnAt = now;
            row.Finished = true;
            return Task.FromResult(OpStatus.Ok);
        }
    }

    /// <inheritdoc />
    public Task<(OpStatus Status, bool Recorded)> DismissAsync(OrganizationId organizationId, MemberId memberId, Guid announcementId, DateTimeOffset now, CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (this.Find(organizationId, announcementId) is not { } row || !IsActive(row, now))
            {
                return Task.FromResult((OpStatus.NotFound, false));
            }

            return Task.FromResult((OpStatus.Ok, _receipts.Add((organizationId, announcementId, memberId))));
        }
    }

    /// <inheritdoc />
    public Task<bool> ProcessDueAsync(OrganizationId organizationId, DateTimeOffset now, CancellationToken ct = default)
    {
        lock (_gate)
        {
            bool changed = false;
            foreach (Row row in _rows.Where(r => r.OrganizationId == organizationId))
            {
                if (!row.Started && IsActive(row, now))
                {
                    row.Started = changed = true;
                }

                if (!row.Finished && row.Content.EndsAt <= now)
                {
                    row.Finished = changed = true;
                }
            }

            return Task.FromResult(changed);
        }
    }

    private static bool IsActive(Row row, DateTimeOffset now)
        => row.WithdrawnAt is null && row.Content.StartsAt <= now && row.Content.EndsAt > now;

    private Row? Find(OrganizationId organizationId, Guid id) => _rows.FirstOrDefault(r => r.OrganizationId == organizationId && r.Id == id);

    private bool Exceeds(OrganizationId organizationId, Guid id, AnnouncementDraft draft)
        => AnnouncementPolicy.ExceedsActiveLimit(
            draft.StartsAt,
            draft.EndsAt,
            [.. _rows.Where(r => r.OrganizationId == organizationId && r.Id != id && r.WithdrawnAt is null).Select(static r => (r.Content.StartsAt, r.Content.EndsAt))]);

    private sealed class Row
    {
        public required OrganizationId OrganizationId { get; init; }

        public required Guid Id { get; init; }

        public required MemberId Author { get; init; }

        public required AnnouncementDraft Content { get; set; }

        public DateTimeOffset? WithdrawnAt { get; set; }

        public bool Started { get; set; }

        public bool Finished { get; set; }

        public DateTimeOffset UpdatedAt { get; set; }
    }
}
