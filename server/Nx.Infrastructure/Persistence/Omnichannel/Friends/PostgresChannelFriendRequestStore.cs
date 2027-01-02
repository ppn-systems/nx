// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Friends;
using Nx.Infrastructure.Persistence.Identity.Audit;

namespace Nx.Infrastructure.Persistence.Omnichannel.Friends;

/// <summary>
/// PostgreSQL implementation of <see cref="IChannelFriendRequestStore"/>. The cooldown check, the daily count and the insert run in one
/// transaction behind a per-account advisory lock, so concurrent reservations can never exceed the cap. It stores no phone, name or greeting.
/// </summary>
public sealed class PostgresChannelFriendRequestStore : IChannelFriendRequestStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresChannelFriendRequestStore"/>.</summary>
    public PostgresChannelFriendRequestStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<ChannelFriendReservation> TryReserveAsync(ChannelFriendRequestRecord row, AuditLogEntry audit, int dailyCap, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(audit);
        if (row.Kind == ChannelFriendRequestKind.Undo)
        {
            throw new ArgumentException("An undo row is reserved with TryReserveUndoAsync.", nameof(row));
        }

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, row.OrganizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using (NpgsqlCommand lockCmd = new(ChannelFriendRequestSql.AccountLock, session.Connection, session.Transaction))
            {
                lockCmd.AddValue(row.OrganizationId.Value);
                lockCmd.AddValue(row.ChannelAccountId);
                _ = await lockCmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            }

            using (NpgsqlCommand exists = new(ChannelFriendRequestSql.AccountExists, session.Connection, session.Transaction))
            {
                exists.AddValue(row.OrganizationId.Value);
                exists.AddValue(row.ChannelAccountId);
                if (await exists.ExecuteScalarAsync(ct).ConfigureAwait(false) is null)
                {
                    return ChannelFriendReservation.AccountNotFound;
                }
            }

            if (row.Kind == ChannelFriendRequestKind.Send)
            {
                if (row.ProviderUserId is null)
                {
                    return ChannelFriendReservation.AccountNotFound;
                }

                using NpgsqlCommand cooldown = new(ChannelFriendRequestSql.CooldownActive, session.Connection, session.Transaction);
                cooldown.AddValue(row.OrganizationId.Value);
                cooldown.AddValue(row.ChannelAccountId);
                cooldown.AddValue(row.ProviderUserId);
                cooldown.AddValue(nowUtc - ChannelFriendRequestPolicy.Cooldown);
                cooldown.AddValue((short)ChannelFriendRequestKind.Send);
                if (await cooldown.ExecuteScalarAsync(ct).ConfigureAwait(false) is not null)
                {
                    return ChannelFriendReservation.CooldownActive;
                }
            }

            using (NpgsqlCommand count = new(ChannelFriendRequestSql.CountInWindow, session.Connection, session.Transaction))
            {
                count.AddValue(row.OrganizationId.Value);
                count.AddValue(row.ChannelAccountId);
                count.AddValue((short)row.Kind);
                count.AddValue(nowUtc - ChannelFriendRequestPolicy.Window);
                object? scalar = await count.ExecuteScalarAsync(ct).ConfigureAwait(false);
                if (scalar is not long used || used >= dailyCap)
                {
                    return ChannelFriendReservation.DailyCapReached;
                }
            }

            try
            {
                using NpgsqlCommand insert = new(ChannelFriendRequestSql.Insert, session.Connection, session.Transaction);
                insert.AddValue(row.OrganizationId.Value);
                insert.AddValue(row.Id);
                insert.AddValue(row.ChannelAccountId);
                insert.AddValue((short)row.Kind);
                insert.AddValue((short)row.Status);
                insert.AddValue(row.ProviderUserId);
                insert.AddValue(row.RelatedRequestId);
                insert.AddValue(row.RequestedByMemberId.Value);
                insert.AddValue(row.ErrorCode);
                insert.AddValue(row.CreatedAt);
                insert.AddValue(row.UpdatedAt);
                _ = await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ForeignKeyViolation)
            {
                return ChannelFriendReservation.AccountNotFound;
            }

            await AuditLogWriter.InsertAuditLogAsync(session, row.OrganizationId, audit, ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return ChannelFriendReservation.Reserved;
        }
    }

    /// <inheritdoc />
    public async Task<ChannelFriendReservation> TryReserveUndoAsync(ChannelFriendRequestRecord undoRow, AuditLogEntry audit, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(undoRow);
        ArgumentNullException.ThrowIfNull(audit);
        if (undoRow.Kind != ChannelFriendRequestKind.Undo || undoRow.RelatedRequestId is not Guid targetId || undoRow.ProviderUserId is null)
        {
            return ChannelFriendReservation.TargetNotUndoable;
        }

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, undoRow.OrganizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using (NpgsqlCommand lockCmd = new(ChannelFriendRequestSql.AccountLock, session.Connection, session.Transaction))
            {
                lockCmd.AddValue(undoRow.OrganizationId.Value);
                lockCmd.AddValue(undoRow.ChannelAccountId);
                _ = await lockCmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            }

            using (NpgsqlCommand exists = new(ChannelFriendRequestSql.AccountExists, session.Connection, session.Transaction))
            {
                exists.AddValue(undoRow.OrganizationId.Value);
                exists.AddValue(undoRow.ChannelAccountId);
                if (await exists.ExecuteScalarAsync(ct).ConfigureAwait(false) is null)
                {
                    return ChannelFriendReservation.AccountNotFound;
                }
            }

            using (NpgsqlCommand target = new(ChannelFriendRequestSql.UndoTarget, session.Connection, session.Transaction))
            {
                target.AddValue(undoRow.OrganizationId.Value);
                target.AddValue(targetId);
                target.AddValue(undoRow.ChannelAccountId);
                target.AddValue((short)ChannelFriendRequestKind.Send);
                target.AddValue((short)ChannelFriendRequestStatus.Sent);
                object? stored = await target.ExecuteScalarAsync(ct).ConfigureAwait(false);
                if (stored is not string providerUserId || !string.Equals(providerUserId, undoRow.ProviderUserId, StringComparison.Ordinal))
                {
                    return ChannelFriendReservation.TargetNotUndoable;
                }
            }

            using (NpgsqlCommand inFlight = new(ChannelFriendRequestSql.UndoInFlight, session.Connection, session.Transaction))
            {
                inFlight.AddValue(undoRow.OrganizationId.Value);
                inFlight.AddValue(undoRow.ChannelAccountId);
                inFlight.AddValue((short)ChannelFriendRequestKind.Undo);
                inFlight.AddValue(targetId);
                inFlight.AddValue((short)ChannelFriendRequestStatus.Pending);
                if (await inFlight.ExecuteScalarAsync(ct).ConfigureAwait(false) is not null)
                {
                    return ChannelFriendReservation.TargetNotUndoable;
                }
            }

            try
            {
                using NpgsqlCommand insert = new(ChannelFriendRequestSql.Insert, session.Connection, session.Transaction);
                insert.AddValue(undoRow.OrganizationId.Value);
                insert.AddValue(undoRow.Id);
                insert.AddValue(undoRow.ChannelAccountId);
                insert.AddValue((short)undoRow.Kind);
                insert.AddValue((short)undoRow.Status);
                insert.AddValue(undoRow.ProviderUserId);
                insert.AddValue(undoRow.RelatedRequestId);
                insert.AddValue(undoRow.RequestedByMemberId.Value);
                insert.AddValue(undoRow.ErrorCode);
                insert.AddValue(undoRow.CreatedAt);
                insert.AddValue(undoRow.UpdatedAt);
                _ = await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ForeignKeyViolation)
            {
                return ChannelFriendReservation.AccountNotFound;
            }

            await AuditLogWriter.InsertAuditLogAsync(session, undoRow.OrganizationId, audit, ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return ChannelFriendReservation.Reserved;
        }
    }

    /// <inheritdoc />
    public async Task<bool> CompleteUndoAsync(OrganizationId organizationId, Guid undoRequestId, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(ChannelFriendRequestSql.CompleteUndo, session.Connection, session.Transaction);
            cmd.AddValue(organizationId.Value);
            cmd.AddValue(undoRequestId);
            cmd.AddValue((short)ChannelFriendRequestStatus.Withdrawn);
            cmd.AddValue(nowUtc);
            cmd.AddValue((short)ChannelFriendRequestKind.Undo);
            cmd.AddValue((short)ChannelFriendRequestStatus.Pending);
            cmd.AddValue((short)ChannelFriendRequestKind.Send);
            cmd.AddValue((short)ChannelFriendRequestStatus.Sent);
            cmd.AddValue((short)ChannelFriendRequestStatus.Failed);
            int changed = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return changed > 0;
        }
    }

    /// <inheritdoc />
    public async Task<ChannelFriendRequestRecord?> GetAsync(OrganizationId organizationId, Guid id, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(ChannelFriendRequestSql.Get, session.Connection, session.Transaction);
            cmd.AddValue(organizationId.Value);
            cmd.AddValue(id);
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    return null;
                }

                return new ChannelFriendRequestRecord
                {
                    OrganizationId = new OrganizationId(reader.GetGuid(0)),
                    Id = reader.GetGuid(1),
                    ChannelAccountId = reader.GetGuid(2),
                    Kind = (ChannelFriendRequestKind)reader.GetInt16(3),
                    Status = (ChannelFriendRequestStatus)reader.GetInt16(4),
                    ProviderUserId = await reader.IsDBNullAsync(5, ct).ConfigureAwait(false) ? null : reader.GetString(5),
                    RelatedRequestId = await reader.IsDBNullAsync(6, ct).ConfigureAwait(false) ? null : reader.GetGuid(6),
                    RequestedByMemberId = new MemberId(reader.GetGuid(7)),
                    ErrorCode = await reader.IsDBNullAsync(8, ct).ConfigureAwait(false) ? null : reader.GetString(8),
                    CreatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(9, ct).ConfigureAwait(false),
                    UpdatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(10, ct).ConfigureAwait(false),
                    ConversationId = await reader.ReadNullableGuidAsync(11, ct).ConfigureAwait(false),
                    Seq = await reader.IsDBNullAsync(12, ct).ConfigureAwait(false) ? null : reader.GetInt64(12),
                };
            }
        }
    }

    /// <inheritdoc />
    public async Task<ChannelFriendBlockStreak> GetBlockStreakAsync(OrganizationId organizationId, Guid channelAccountId, DateTimeOffset sinceUtc, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(ChannelFriendRequestSql.BlockStreak, session.Connection, session.Transaction);
            cmd.AddValue(organizationId.Value);
            cmd.AddValue(channelAccountId);
            cmd.AddValue(sinceUtc);
            cmd.AddValue((short)ChannelFriendRequestStatus.Blocked);
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    return new ChannelFriendBlockStreak(0, null);
                }

                int count = checked((int)reader.GetInt64(0));
                DateTimeOffset? last = await reader.IsDBNullAsync(1, ct).ConfigureAwait(false)
                    ? null
                    : await reader.GetFieldValueAsync<DateTimeOffset>(1, ct).ConfigureAwait(false);
                return new ChannelFriendBlockStreak(count, last);
            }
        }
    }

    /// <inheritdoc />
    public async Task<bool> SetOutcomeAsync(
        OrganizationId organizationId,
        Guid id,
        ChannelFriendRequestStatus status,
        string? providerUserId,
        string? errorCode,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(ChannelFriendRequestSql.SetOutcome, session.Connection, session.Transaction);
            cmd.AddValue(organizationId.Value);
            cmd.AddValue(id);
            cmd.AddValue((short)status);
            cmd.AddValue(providerUserId);
            cmd.AddValue(errorCode);
            cmd.AddValue(nowUtc);
            cmd.AddValue((short)ChannelFriendRequestStatus.Pending);
            int changed = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return changed > 0;
        }
    }

    /// <inheritdoc />
    public async Task<int> ExpireStaleAsync(OrganizationId organizationId, Guid? channelAccountId, DateTimeOffset nowUtc, TimeSpan commandLifetime, TimeSpan grace, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(ChannelFriendRequestSql.ExpireStale, session.Connection, session.Transaction);
            cmd.AddValue(organizationId.Value);
            cmd.AddValue(channelAccountId);
            cmd.AddValue((short)ConnectorCommandKind.FindUserByPhone);
            cmd.AddValue((short)ConnectorCommandKind.SendFriendRequest);
            cmd.AddValue((short)ConnectorCommandState.Expired);
            cmd.AddValue((short)ConnectorCommandState.Pending);
            cmd.AddValue((short)ConnectorCommandState.Running);
            cmd.AddValue(nowUtc);
            cmd.AddValue(nowUtc - grace);
            cmd.AddValue((short)ChannelFriendRequestStatus.Failed);
            cmd.AddValue(ChannelFriendRequestPolicy.ExpiredErrorCode);
            cmd.AddValue((short)ChannelFriendRequestStatus.Pending);
            cmd.AddValue(nowUtc - commandLifetime - grace);
            cmd.AddValue((short)ConnectorCommandKind.UndoFriendRequest);
            cmd.AddValue((short)ConnectorCommandKind.AcceptFriendRequest);
            cmd.AddValue((short)ConnectorCommandKind.DeclineFriendRequest);
            int changed = (int)(long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
            await session.CommitAsync(ct).ConfigureAwait(false);
            return changed;
        }
    }
}
