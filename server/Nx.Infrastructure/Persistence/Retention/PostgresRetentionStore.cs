// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Retention;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence.Push;

namespace Nx.Infrastructure.Persistence.Retention;

/// <summary>
/// PostgreSQL implementation of <see cref="IRetentionStore"/>. Every method runs in one organization session (forced RLS) with a
/// transaction-local statement timeout; only the organization registry listing runs without a tenant context.
/// </summary>
public sealed class PostgresRetentionStore : IRetentionStore
{
    private readonly NpgsqlDataSource _dataSource;

    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a new <see cref="PostgresRetentionStore"/>.</summary>
    public PostgresRetentionStore(NpgsqlDataSource dataSource, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OrganizationRetentionState>> ListOrganizationRetentionStateAsync(CancellationToken ct = default)
    {
        NpgsqlConnection connection = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(RetentionSql.ListOrganizationRetentionState, connection);
            List<OrganizationRetentionState> items = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    items.Add(new OrganizationRetentionState(new OrganizationId(reader.GetGuid(0)), reader.GetBoolean(1)));
                }
            }

            return items;
        }
    }

    /// <inheritdoc />
    public async Task<TombstoneBatchResult> TombstoneExpiredMessagesAsync(
        OrganizationId organizationId,
        DateTimeOffset expiredBefore,
        DateTimeOffset now,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await this.OpenAsync(organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(RetentionSql.TombstoneExpiredMessages, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(expiredBefore.ToUniversalTime());
            _ = cmd.Parameters.AddWithValue(limit);

            TombstoneBatchResult result = await this.RunTombstoneAsync(session, cmd, organizationId, now, ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return result;
        }
    }

    /// <inheritdoc />
    public async Task<int> QueueRecalledAttachmentsAsync(
        OrganizationId organizationId,
        DateTimeOffset recalledBefore,
        DateTimeOffset now,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await this.OpenAsync(organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(RetentionSql.QueueRecalledChatAttachments, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(recalledBefore.ToUniversalTime());
            _ = cmd.Parameters.AddWithValue(now.ToUniversalTime());
            _ = cmd.Parameters.AddWithValue(limit);

            int promoted = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) as int? ?? 0;
            await session.CommitAsync(ct).ConfigureAwait(false);
            return promoted;
        }
    }

    /// <inheritdoc />
    public Task<int> QueueUnusedProfilePicturesAsync(
        OrganizationId organizationId,
        DateTimeOffset committedBefore,
        DateTimeOffset now,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        return this.LockThenQueueAsync(
            organizationId,
            RetentionSql.LockUnusedProfilePictures,
            RetentionSql.QueueUnusedProfilePictures,
            [committedBefore.ToUniversalTime()],
            now,
            limit,
            ct);
    }

    /// <inheritdoc />
    public Task<int> QueueUnheldFilesAsync(
        OrganizationId organizationId,
        UnheldFileKind kind,
        DateTimeOffset committedFrom,
        DateTimeOffset committedBefore,
        DateTimeOffset now,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        (string lockSql, string queueSql) = kind switch
        {
            UnheldFileKind.ChatAttachment => (RetentionSql.LockUnsentChatAttachments, RetentionSql.QueueUnsentChatAttachments),
            UnheldFileKind.CustomerMedia => (RetentionSql.LockUnheldCustomerMedia, RetentionSql.QueueUnheldCustomerMedia),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        return this.LockThenQueueAsync(
            organizationId,
            lockSql,
            queueSql,
            [committedFrom.ToUniversalTime(), committedBefore.ToUniversalTime()],
            now,
            limit,
            ct);
    }

    // Two statements of one transaction: the first locks candidates, the second tests them again with a new snapshot and queues
    // them. Both take the organization id and then the bounds.
    private async Task<int> LockThenQueueAsync(
        OrganizationId organizationId,
        string lockSql,
        string queueSql,
        DateTimeOffset[] bounds,
        DateTimeOffset now,
        int limit,
        CancellationToken ct)
    {
        OrganizationDbSession session = await this.OpenAsync(organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            List<Guid> locked = [];
            using (NpgsqlCommand pick = new(lockSql, session.Connection, session.Transaction))
            {
                _ = pick.Parameters.AddWithValue(organizationId.Value);
                foreach (DateTimeOffset bound in bounds)
                {
                    _ = pick.Parameters.AddWithValue(bound);
                }

                _ = pick.Parameters.AddWithValue(limit);

                NpgsqlDataReader reader = await pick.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        locked.Add(reader.GetGuid(0));
                    }
                }
            }

            if (locked.Count == 0)
            {
                return 0;
            }

            using NpgsqlCommand queue = new(queueSql, session.Connection, session.Transaction);
            _ = queue.Parameters.AddWithValue(organizationId.Value);
            foreach (DateTimeOffset bound in bounds)
            {
                _ = queue.Parameters.AddWithValue(bound);
            }

            _ = queue.Parameters.AddWithValue(now.ToUniversalTime());
            _ = queue.Parameters.AddWithValue(locked.ToArray());

            int queued = await queue.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return queued;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ClearedHistoryRoom>> ListClearedHistoryRoomsAsync(
        OrganizationId organizationId,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await this.OpenAsync(organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(RetentionSql.ListClearedHistoryRooms, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(limit);

            List<ClearedHistoryRoom> rooms = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    rooms.Add(new ClearedHistoryRoom(new RoomId(reader.GetGuid(0)), reader.GetInt64(1), reader.GetInt64(2)));
                }
            }

            return rooms;
        }
    }

    /// <inheritdoc />
    public async Task<TombstoneBatchResult> TombstoneClearedMessagesAsync(
        OrganizationId organizationId,
        RoomId roomId,
        long fromExclusive,
        long toInclusive,
        DateTimeOffset now,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await this.OpenAsync(organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(RetentionSql.TombstoneClearedMessages, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(roomId.Value);
            _ = cmd.Parameters.AddWithValue(fromExclusive);
            _ = cmd.Parameters.AddWithValue(toInclusive);
            _ = cmd.Parameters.AddWithValue(limit);

            TombstoneBatchResult result = await this.RunTombstoneAsync(session, cmd, organizationId, now, ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return result;
        }
    }

    /// <inheritdoc />
    public async Task AdvanceRoomPurgeWatermarkAsync(OrganizationId organizationId, RoomId roomId, long newValue, CancellationToken ct = default)
    {
        OrganizationDbSession session = await this.OpenAsync(organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(RetentionSql.AdvanceRoomPurgeWatermark, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(roomId.Value);
            _ = cmd.Parameters.AddWithValue(newValue);
            _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<int> PurgeAuditLogAsync(
        OrganizationId organizationId,
        DateTimeOffset signInCutoff,
        DateTimeOffset auditCutoff,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await this.OpenAsync(organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(RetentionSql.PurgeAuditLog, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(signInCutoff.ToUniversalTime());
            _ = cmd.Parameters.AddWithValue(auditCutoff.ToUniversalTime());
            _ = cmd.Parameters.AddWithValue(limit);

            object? scalar = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return scalar is int deleted ? deleted : 0;
        }
    }

    /// <inheritdoc />
    public async Task<int> PurgeCareFiguresAsync(OrganizationId organizationId, DateTimeOffset cutoff, int limit, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await this.OpenAsync(organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(RetentionSql.PurgeCareFigures, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(cutoff.ToUniversalTime());
            _ = cmd.Parameters.AddWithValue(limit);

            object? scalar = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return scalar is int deleted ? deleted : 0;
        }
    }

    /// <inheritdoc />
    public async Task<int> PurgeDeviceSessionsAsync(OrganizationId organizationId, DateTimeOffset cutoff, int limit, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await this.OpenAsync(organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(RetentionSql.PurgeDeviceSessions, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(cutoff.ToUniversalTime());
            _ = cmd.Parameters.AddWithValue(limit);

            int deleted = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            // Push devices have no foreign key to their session, so the rows of ended and purged sessions are invalidated here.
            using NpgsqlCommand devices = new(PushSql.InvalidateDevicesOfEndedSessions, session.Connection, session.Transaction);
            _ = devices.Parameters.AddWithValue(organizationId.Value);
            _ = devices.Parameters.AddWithValue(_timeProvider.GetUtcNow());
            _ = await devices.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            await session.CommitAsync(ct).ConfigureAwait(false);
            return deleted;
        }
    }

    /// <inheritdoc />
    public async Task<int> PurgeAnnouncementsAsync(OrganizationId organizationId, DateTimeOffset endedBefore, int limit, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await this.OpenAsync(organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(RetentionSql.PurgeAnnouncements, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(endedBefore.ToUniversalTime());
            _ = cmd.Parameters.AddWithValue(limit);
            int deleted = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return deleted;
        }
    }

    /// <inheritdoc />
    public async Task<int> PurgeNotificationOutboxAsync(OrganizationId organizationId, DateTimeOffset cutoff, int limit, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await this.OpenAsync(organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(RetentionSql.PurgeNotificationOutbox, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(cutoff.ToUniversalTime());
            _ = cmd.Parameters.AddWithValue(limit);

            int deleted = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return deleted;
        }
    }

    /// <inheritdoc />
    public async Task<int> PurgeConnectorCommandsAsync(OrganizationId organizationId, DateTimeOffset expiredBefore, int limit, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await this.OpenAsync(organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(RetentionSql.PurgeConnectorCommands, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(expiredBefore.ToUniversalTime());
            _ = cmd.Parameters.AddWithValue(limit);

            int deleted = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return deleted;
        }
    }

    /// <inheritdoc />
    public async Task<int> PurgePollActionsAsync(OrganizationId organizationId, DateTimeOffset createdBefore, int limit, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await this.OpenAsync(organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(RetentionSql.PurgePollActions, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(createdBefore.ToUniversalTime());
            _ = cmd.Parameters.AddWithValue(limit);

            int deleted = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return deleted;
        }
    }

    /// <inheritdoc />
    public async Task<int> PurgeInvalidatedPushDevicesAsync(OrganizationId organizationId, DateTimeOffset invalidatedBefore, int limit, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await this.OpenAsync(organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(RetentionSql.PurgeInvalidatedPushDevices, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(invalidatedBefore.ToUniversalTime());
            _ = cmd.Parameters.AddWithValue(limit);

            int deleted = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return deleted;
        }
    }

    /// <inheritdoc />
    public async Task<int> ForgetFriendRequestPeopleAsync(OrganizationId organizationId, DateTimeOffset createdBefore, int limit, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await this.OpenAsync(organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(RetentionSql.ForgetFriendRequestPeople, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(createdBefore.ToUniversalTime());
            _ = cmd.Parameters.AddWithValue(limit);

            int changed = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return changed;
        }
    }

    /// <inheritdoc />
    public async Task<int> PurgeMarkerPushesAsync(OrganizationId organizationId, DateTimeOffset createdBefore, int limit, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await this.OpenAsync(organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(RetentionSql.PurgeMarkerPushes, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(createdBefore.ToUniversalTime());
            _ = cmd.Parameters.AddWithValue(limit);

            int changed = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return changed;
        }
    }

    private async Task<OrganizationDbSession> OpenAsync(OrganizationId organizationId, CancellationToken ct)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        try
        {
            using NpgsqlCommand timeout = new(RetentionSql.SetStatementTimeout, session.Connection, session.Transaction);
            _ = await timeout.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            return session;
        }
        catch
        {
            await session.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Runs the tombstone statement, then queues the cleared attachments in the same transaction.</summary>
    private async Task<TombstoneBatchResult> RunTombstoneAsync(
        OrganizationDbSession session,
        NpgsqlCommand tombstone,
        OrganizationId organizationId,
        DateTimeOffset now,
        CancellationToken ct)
    {
        int messages = 0;
        List<Guid> attachmentIds = [];
        HashSet<(Guid RoomId, Guid MemberId)> mentionTargets = [];
        NpgsqlDataReader reader = await tombstone.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                if (await reader.IsDBNullAsync(1, ct).ConfigureAwait(false))
                {
                    // A tombstoned message row (a mention row has a non-null room id in column 1).
                    messages++;
                    if (await reader.ReadNullableGuidAsync(0, ct).ConfigureAwait(false) is { } attachmentId)
                    {
                        attachmentIds.Add(attachmentId);
                    }
                }
                else
                {
                    _ = mentionTargets.Add((
                        await reader.GetFieldValueAsync<Guid>(1, ct).ConfigureAwait(false),
                        await reader.GetFieldValueAsync<Guid>(2, ct).ConfigureAwait(false)));
                }
            }
        }

        int queued = 0;
        if (attachmentIds.Count > 0)
        {
            using NpgsqlCommand queue = new(RetentionSql.QueueUnreferencedChatAttachments, session.Connection, session.Transaction);
            _ = queue.Parameters.AddWithValue(organizationId.Value);
            _ = queue.Parameters.AddWithValue(attachmentIds.ToArray());
            _ = queue.Parameters.AddWithValue(now.ToUniversalTime());
            queued = await queue.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        if (mentionTargets.Count > 0)
        {
            await this.RecomputeMentionCountsAsync(session, organizationId, mentionTargets, now, ct).ConfigureAwait(false);
        }

        return new TombstoneBatchResult(messages, queued);
    }

    /// <summary>
    /// Recomputes <c>room_member.mention_count</c> for the members whose mention rows were just deleted. Rows locked by a concurrent writer are
    /// skipped (never waited on) and healed by the next <c>MarkRoomRead</c>.
    /// </summary>
    private async Task RecomputeMentionCountsAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        HashSet<(Guid RoomId, Guid MemberId)> targets,
        DateTimeOffset now,
        CancellationToken ct)
    {
        Guid[] roomIds = new Guid[targets.Count];
        Guid[] memberIds = new Guid[targets.Count];
        int index = 0;
        foreach ((Guid roomId, Guid memberId) in targets)
        {
            roomIds[index] = roomId;
            memberIds[index] = memberId;
            index++;
        }

        List<Guid> lockedRooms = [];
        List<Guid> lockedMembers = [];
        using (NpgsqlCommand lockTargets = new(RetentionSql.LockMentionTargetsSkipLocked, session.Connection, session.Transaction))
        {
            _ = lockTargets.Parameters.AddWithValue(organizationId.Value);
            _ = lockTargets.Parameters.AddWithValue(roomIds);
            _ = lockTargets.Parameters.AddWithValue(memberIds);
            NpgsqlDataReader reader = await lockTargets.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    lockedRooms.Add(await reader.GetFieldValueAsync<Guid>(0, ct).ConfigureAwait(false));
                    lockedMembers.Add(await reader.GetFieldValueAsync<Guid>(1, ct).ConfigureAwait(false));
                }
            }
        }

        if (lockedMembers.Count == 0)
        {
            return;
        }

        using NpgsqlCommand recompute = new(RetentionSql.RecomputeMentionCounts, session.Connection, session.Transaction);
        _ = recompute.Parameters.AddWithValue(organizationId.Value);
        _ = recompute.Parameters.AddWithValue(lockedRooms.ToArray());
        _ = recompute.Parameters.AddWithValue(lockedMembers.ToArray());
        _ = recompute.Parameters.AddWithValue(now.ToUniversalTime());
        _ = await recompute.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
