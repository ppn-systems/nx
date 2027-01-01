// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Abstractions.Persistence.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Announcements;
using Nx.Contracts.Identity.Audit;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Identity.Audit;
using Nx.Infrastructure.Persistence.Identity.Audit;

namespace Nx.Infrastructure.Persistence.Identity;

/// <summary>PostgreSQL implementation of <see cref="IAnnouncementStore"/>; every method runs in one organization session.</summary>
public sealed class PostgresAnnouncementStore : IAnnouncementStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresAnnouncementStore"/>.</summary>
    public PostgresAnnouncementStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<MemberAnnouncement>> ListActiveAsync(OrganizationId organizationId, MemberId memberId, DateTimeOffset now, CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand command = Command(db, AnnouncementSql.ListActive, organizationId.Value, memberId.Value, now.ToUniversalTime());
            List<MemberAnnouncement> rows = [];
            NpgsqlDataReader reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    rows.Add(new MemberAnnouncement(reader.GetGuid(0), await ReadContentAsync(reader, ct).ConfigureAwait(false), reader.GetBoolean(6)));
                }
            }

            return rows;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ManagedAnnouncement>> ListAsync(OrganizationId organizationId, DateTimeOffset? beforeEndsAt, Guid beforeId, int limit, CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand command = new(AnnouncementSql.List, db.Connection, db.Transaction);
            _ = command.Parameters.AddWithValue(organizationId.Value);
            _ = command.Parameters.Add(new NpgsqlParameter
            {
                NpgsqlDbType = NpgsqlDbType.TimestampTz,
                Value = beforeEndsAt is { } before ? before.ToUniversalTime() : DBNull.Value,
            });
            _ = command.Parameters.AddWithValue(beforeId);
            _ = command.Parameters.AddWithValue(limit);

            List<ManagedAnnouncement> rows = [];
            NpgsqlDataReader reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    bool erased = reader.GetBoolean(8);
                    rows.Add(new ManagedAnnouncement(
                        reader.GetGuid(0),
                        await ReadContentAsync(reader, ct).ConfigureAwait(false),
                        await reader.IsDBNullAsync(6, ct).ConfigureAwait(false) ? null : await reader.GetFieldValueAsync<DateTimeOffset>(6, ct).ConfigureAwait(false),
                        erased ? string.Empty : reader.GetString(7),
                        erased,
                        reader.GetInt32(9),
                        await reader.GetFieldValueAsync<DateTimeOffset>(10, ct).ConfigureAwait(false)));
                }
            }

            return rows;
        }
    }

    /// <inheritdoc />
    public async Task<OpStatus> CreateAsync(OrganizationId organizationId, MemberId actorId, AnnouncementDraft draft, DateTimeOffset now, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            await LockAsync(db, organizationId, ct).ConfigureAwait(false);
            Guid id = Guid.CreateVersion7();
            if (await ExceedsLimitAsync(db, organizationId, id, draft, ct).ConfigureAwait(false))
            {
                return OpStatus.Conflict;
            }

            using (NpgsqlCommand insert = Command(
                db,
                AnnouncementSql.Insert,
                organizationId.Value,
                id,
                actorId.Value,
                draft.Title,
                draft.Body,
                (short)draft.Level,
                draft.StartsAt.ToUniversalTime(),
                draft.EndsAt.ToUniversalTime(),
                now.ToUniversalTime()))
            {
                _ = await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await AuditAsync(db, organizationId, actorId, AuditAction.AnnouncementCreated, id, now, ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return OpStatus.Ok;
        }
    }

    /// <inheritdoc />
    public async Task<OpStatus> UpdatePlannedAsync(OrganizationId organizationId, MemberId actorId, Guid announcementId, AnnouncementDraft draft, DateTimeOffset seenUpdatedAt, DateTimeOffset now, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            await LockAsync(db, organizationId, ct).ConfigureAwait(false);
            if (await ReadTimesAsync(db, organizationId, announcementId, ct).ConfigureAwait(false) is not { } times)
            {
                return OpStatus.NotFound;
            }

            // The worker may have handled the start while this waited for the row, so the time alone does not tell.
            // A different change time means that somebody else corrected it since the editor read it.
            if (times.Withdrawn || times.Started || times.StartsAt <= now
                || times.UpdatedAt.ToUnixTimeMilliseconds() != seenUpdatedAt.ToUnixTimeMilliseconds())
            {
                return OpStatus.Stale;
            }

            if (await ExceedsLimitAsync(db, organizationId, announcementId, draft, ct).ConfigureAwait(false))
            {
                return OpStatus.Conflict;
            }

            using (NpgsqlCommand update = Command(
                db,
                AnnouncementSql.UpdatePlanned,
                organizationId.Value,
                announcementId,
                draft.Title,
                draft.Body,
                (short)draft.Level,
                draft.StartsAt.ToUniversalTime(),
                draft.EndsAt.ToUniversalTime(),
                now.ToUniversalTime()))
            {
                _ = await update.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await AuditAsync(db, organizationId, actorId, AuditAction.AnnouncementChanged, announcementId, now, ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return OpStatus.Ok;
        }
    }

    /// <inheritdoc />
    public Task<OpStatus> EndAsync(OrganizationId organizationId, MemberId actorId, Guid announcementId, DateTimeOffset now, CancellationToken ct = default)
        => this.CloseAsync(organizationId, actorId, announcementId, withdraw: false, now, ct);

    /// <inheritdoc />
    public Task<OpStatus> WithdrawAsync(OrganizationId organizationId, MemberId actorId, Guid announcementId, DateTimeOffset now, CancellationToken ct = default)
        => this.CloseAsync(organizationId, actorId, announcementId, withdraw: true, now, ct);

    /// <inheritdoc />
    public async Task<(OpStatus Status, bool Recorded)> DismissAsync(OrganizationId organizationId, MemberId memberId, Guid announcementId, DateTimeOffset now, CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using (NpgsqlCommand active = Command(db, AnnouncementSql.IsActive, organizationId.Value, announcementId, now.ToUniversalTime()))
            {
                if (await active.ExecuteScalarAsync(ct).ConfigureAwait(false) is null)
                {
                    return (OpStatus.NotFound, false);
                }
            }

            int recorded;
            using (NpgsqlCommand receipt = Command(db, AnnouncementSql.InsertReceipt, organizationId.Value, announcementId, memberId.Value, now.ToUniversalTime()))
            {
                recorded = await receipt.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await db.CommitAsync(ct).ConfigureAwait(false);
            return (OpStatus.Ok, recorded > 0);
        }
    }

    /// <inheritdoc />
    public async Task<bool> ProcessDueAsync(OrganizationId organizationId, DateTimeOffset now, CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<(Guid Id, AnnouncementLevel Level)> started = [];
            using (NpgsqlCommand mark = Command(db, AnnouncementSql.MarkStarted, organizationId.Value, now.ToUniversalTime()))
            {
                NpgsqlDataReader reader = await mark.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        started.Add((reader.GetGuid(0), (AnnouncementLevel)reader.GetInt16(1)));
                    }
                }
            }

            List<Guid> finished = [];
            using (NpgsqlCommand mark = Command(db, AnnouncementSql.MarkFinished, organizationId.Value, now.ToUniversalTime()))
            {
                NpgsqlDataReader reader = await mark.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        finished.Add(reader.GetGuid(0));
                    }
                }
            }

            // What is not sent by the end is not sent at all.
            foreach (Guid id in finished)
            {
                using NpgsqlCommand push = Command(db, AnnouncementSql.DeletePendingPush, organizationId.Value, id);
                _ = await push.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            foreach ((Guid id, AnnouncementLevel level) in started)
            {
                if (level == AnnouncementLevel.Important)
                {
                    await QueuePushAsync(db, organizationId, id, now, ct).ConfigureAwait(false);
                }
            }

            await db.CommitAsync(ct).ConfigureAwait(false);
            return started.Count > 0 || finished.Count > 0;
        }
    }

    private async Task<OpStatus> CloseAsync(OrganizationId organizationId, MemberId actorId, Guid announcementId, bool withdraw, DateTimeOffset now, CancellationToken ct)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            await LockAsync(db, organizationId, ct).ConfigureAwait(false);
            if (await ReadTimesAsync(db, organizationId, announcementId, ct).ConfigureAwait(false) is not { } times)
            {
                return OpStatus.NotFound;
            }

            // Ending needs it active; withdrawing also takes back one that has not started.
            if (times.Withdrawn || times.EndsAt <= now || (!withdraw && times.StartsAt > now))
            {
                return OpStatus.Stale;
            }

            using (NpgsqlCommand close = Command(db, withdraw ? AnnouncementSql.Withdraw : AnnouncementSql.End, organizationId.Value, announcementId, now.ToUniversalTime()))
            {
                _ = await close.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            using (NpgsqlCommand push = Command(db, AnnouncementSql.DeletePendingPush, organizationId.Value, announcementId))
            {
                _ = await push.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await AuditAsync(db, organizationId, actorId, AuditAction.AnnouncementEnded, announcementId, now, ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return OpStatus.Ok;
        }
    }

    private static async Task QueuePushAsync(OrganizationDbSession db, OrganizationId organizationId, Guid announcementId, DateTimeOffset now, CancellationToken ct)
    {
        List<Guid> members = [];
        using (NpgsqlCommand list = Command(db, AnnouncementSql.ListPushRecipients, organizationId.Value))
        {
            NpgsqlDataReader reader = await list.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    members.Add(reader.GetGuid(0));
                }
            }
        }

        if (members.Count == 0)
        {
            return;
        }

        Guid[] ids = new Guid[members.Count];
        for (int i = 0; i < ids.Length; i++)
        {
            ids[i] = Guid.CreateVersion7();
        }

        using NpgsqlCommand insert = Command(
            db,
            AnnouncementSql.InsertPush,
            organizationId.Value,
            announcementId,
            now.ToUniversalTime(),
            ids,
            members.ToArray(),
            (short)NotificationReason.Announcement);
        _ = await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task LockAsync(OrganizationDbSession db, OrganizationId organizationId, CancellationToken ct)
    {
        using NpgsqlCommand command = Command(db, AnnouncementSql.LockOrganization, organizationId.Value);
        _ = await command.ExecuteScalarAsync(ct).ConfigureAwait(false);
    }

    private static async Task<bool> ExceedsLimitAsync(OrganizationDbSession db, OrganizationId organizationId, Guid announcementId, AnnouncementDraft draft, CancellationToken ct)
    {
        using NpgsqlCommand command = Command(
            db,
            AnnouncementSql.ListOverlapping,
            organizationId.Value,
            draft.StartsAt.ToUniversalTime(),
            draft.EndsAt.ToUniversalTime(),
            announcementId);
        List<(DateTimeOffset Start, DateTimeOffset End)> others = [];
        NpgsqlDataReader reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                others.Add((
                    await reader.GetFieldValueAsync<DateTimeOffset>(0, ct).ConfigureAwait(false),
                    await reader.GetFieldValueAsync<DateTimeOffset>(1, ct).ConfigureAwait(false)));
            }
        }

        return AnnouncementPolicy.ExceedsActiveLimit(draft.StartsAt, draft.EndsAt, others);
    }

    private static async Task<(DateTimeOffset StartsAt, DateTimeOffset EndsAt, bool Withdrawn, bool Started, DateTimeOffset UpdatedAt)?> ReadTimesAsync(
        OrganizationDbSession db, OrganizationId organizationId, Guid announcementId, CancellationToken ct)
    {
        using NpgsqlCommand command = Command(db, AnnouncementSql.GetTimes, organizationId.Value, announcementId);
        NpgsqlDataReader reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                return null;
            }

            return (
                await reader.GetFieldValueAsync<DateTimeOffset>(0, ct).ConfigureAwait(false),
                await reader.GetFieldValueAsync<DateTimeOffset>(1, ct).ConfigureAwait(false),
                !await reader.IsDBNullAsync(2, ct).ConfigureAwait(false),
                reader.GetBoolean(3),
                await reader.GetFieldValueAsync<DateTimeOffset>(4, ct).ConfigureAwait(false));
        }
    }

    // Ids only: neither the title nor the text goes into the audit log.
    private static Task AuditAsync(OrganizationDbSession db, OrganizationId organizationId, MemberId actorId, AuditAction action, Guid announcementId, DateTimeOffset now, CancellationToken ct)
        => AuditLogWriter.InsertAuditLogAsync(
            db,
            organizationId,
            AuditLogEntry.Create(organizationId, actorId, action, now, targetKind: AuditTargetKind.Announcement, targetId: announcementId),
            ct);

    // Columns 1 to 5 of every announcement read.
    private static async Task<AnnouncementDraft> ReadContentAsync(NpgsqlDataReader reader, CancellationToken ct)
        => new(
            reader.GetString(1),
            reader.GetString(2),
            (AnnouncementLevel)reader.GetInt16(3),
            await reader.GetFieldValueAsync<DateTimeOffset>(4, ct).ConfigureAwait(false),
            await reader.GetFieldValueAsync<DateTimeOffset>(5, ct).ConfigureAwait(false));

    private static NpgsqlCommand Command(OrganizationDbSession db, string sql, params object[] values)
    {
        NpgsqlCommand command = new(sql, db.Connection, db.Transaction);
        foreach (object value in values)
        {
            _ = command.Parameters.AddWithValue(value);
        }

        return command;
    }
}
