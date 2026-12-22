// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Identity;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Infrastructure.Persistence.Identity;

/// <summary>
/// PostgreSQL implementation of <see cref="IDeviceSessionStore"/> using hand-written AOT-safe Npgsql commands
/// and transaction-scoped <c>FORCE ROW LEVEL SECURITY</c> via <see cref="OrganizationDbSession"/>.
/// </summary>
public sealed class PostgresDeviceSessionStore : IDeviceSessionStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresDeviceSessionStore"/>.</summary>
    public PostgresDeviceSessionStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<DeviceSessionTokenMatch?> ResolveSessionByTokenHashAsync(byte[] tokenHash, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tokenHash);

        NpgsqlConnection conn = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(DeviceSessionSql.ResolveSessionByTokenHash, conn);
            _ = cmd.Parameters.AddWithValue(tokenHash);

            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    return null;
                }

                return new DeviceSessionTokenMatch(
                    new OrganizationId(reader.GetGuid(0)),
                    new DeviceSessionId(reader.GetGuid(1)));
            }
        }
    }

    /// <inheritdoc />
    public async Task<DeviceSessionRecord?> GetDeviceSessionAsync(
        OrganizationId organizationId,
        DeviceSessionId sessionId,
        CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = db.CreateFirstCommand(DeviceSessionSql.GetDeviceSession);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(sessionId.Value);

            NpgsqlDataReader reader = await db.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                return await reader.ReadAsync(ct).ConfigureAwait(false)
                    ? await IdentityDataReaderMapper.ReadDeviceSessionAsync(reader, ct).ConfigureAwait(false)
                    : null;
            }
        }
    }

    /// <inheritdoc />
    public async Task<DeviceSessionRecord?> RotateDeviceSessionTokenAsync(
        OrganizationId organizationId,
        DeviceSessionId sessionId,
        byte[] expectedCurrentTokenHash,
        byte[] newTokenHash,
        DateTimeOffset prevValidUntil,
        DateTimeOffset nowUtc,
        DateTimeOffset newIdleExpiresAt,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(expectedCurrentTokenHash);
        ArgumentNullException.ThrowIfNull(newTokenHash);

        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            byte[]? evictedRetired3 = null;
            {
                NpgsqlBatchCommand first = db.CreateFirstCommand(DeviceSessionSql.GetDeviceSession);
                _ = first.Parameters.AddWithValue(organizationId.Value);
                _ = first.Parameters.AddWithValue(sessionId.Value);
                NpgsqlDataReader existingReader = await db.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
                await using (existingReader.ConfigureAwait(false))
                {
                    if (await existingReader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        DeviceSessionRecord existing = await IdentityDataReaderMapper.ReadDeviceSessionAsync(existingReader, ct).ConfigureAwait(false);
                        evictedRetired3 = existing.RetiredHash3;
                    }
                }
            }

            DeviceSessionRecord? rotated;
            using (NpgsqlCommand rotateCmd = new(DeviceSessionSql.RotateDeviceSessionToken, db.Connection, db.Transaction))
            {
                _ = rotateCmd.Parameters.AddWithValue(organizationId.Value);
                _ = rotateCmd.Parameters.AddWithValue(sessionId.Value);
                _ = rotateCmd.Parameters.AddWithValue(newTokenHash);
                _ = rotateCmd.Parameters.AddWithValue(prevValidUntil);
                _ = rotateCmd.Parameters.AddWithValue(nowUtc);
                _ = rotateCmd.Parameters.AddWithValue(newIdleExpiresAt);
                _ = rotateCmd.Parameters.AddWithValue(expectedCurrentTokenHash);

                NpgsqlDataReader reader = await rotateCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    rotated = await reader.ReadAsync(ct).ConfigureAwait(false)
                        ? await IdentityDataReaderMapper.ReadDeviceSessionAsync(reader, ct).ConfigureAwait(false)
                        : null;
                }
            }

            if (rotated is null)
            {
                return null;
            }

            if (evictedRetired3 is not null)
            {
                using NpgsqlCommand delCmd = new(DeviceSessionSql.DeleteTokenLookupByHash, db.Connection, db.Transaction);
                _ = delCmd.Parameters.AddWithValue(organizationId.Value);
                _ = delCmd.Parameters.AddWithValue(sessionId.Value);
                _ = delCmd.Parameters.AddWithValue(evictedRetired3);
                _ = await delCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            using (NpgsqlCommand insertLookup = new(DeviceSessionSql.InsertTokenLookup, db.Connection, db.Transaction))
            {
                _ = insertLookup.Parameters.AddWithValue(newTokenHash);
                _ = insertLookup.Parameters.AddWithValue(organizationId.Value);
                _ = insertLookup.Parameters.AddWithValue(sessionId.Value);
                _ = await insertLookup.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await db.CommitAsync(ct).ConfigureAwait(false);
            return rotated;
        }
    }

    /// <inheritdoc />
    public async Task TouchDeviceSessionAsync(
        OrganizationId organizationId,
        DeviceSessionId sessionId,
        DateTimeOffset nowUtc,
        DateTimeOffset newIdleExpiresAt,
        CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = db.CreateFirstCommand(DeviceSessionSql.TouchDeviceSession);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(sessionId.Value);
            _ = first.Parameters.AddWithValue(nowUtc);
            _ = first.Parameters.AddWithValue(newIdleExpiresAt);
            _ = await db.ExecuteFirstNonQueryAsync(ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DeviceSessionId>> RenewOpenSessionsAsync(
        OrganizationId organizationId,
        IReadOnlyList<DeviceSessionId> sessionIds,
        DateTimeOffset nowUtc,
        DateTimeOffset newIdleExpiresAt,
        DateTimeOffset renewIfExpiringBefore,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(sessionIds);

        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = db.CreateFirstCommand(DeviceSessionSql.RenewOpenSessions);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(DeviceSessionRevocation.ToGuids(sessionIds));
            _ = first.Parameters.AddWithValue(nowUtc);
            _ = first.Parameters.AddWithValue(newIdleExpiresAt);
            _ = first.Parameters.AddWithValue(renewIfExpiringBefore);

            List<DeviceSessionId> live = [];
            NpgsqlDataReader reader = await db.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    live.Add(new DeviceSessionId(reader.GetGuid(0)));
                }
            }

            await db.CommitAsync(ct).ConfigureAwait(false);
            return live;
        }
    }

    /// <inheritdoc />
    public async Task<bool> RevokeDeviceSessionAsync(
        OrganizationId organizationId,
        DeviceSessionId sessionId,
        MemberId? requiredOwnerMemberId,
        SessionRevokeReason reason,
        DateTimeOffset nowUtc,
        AuditLogEntry auditEntry,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(auditEntry);

        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            int affected;
            if (requiredOwnerMemberId is { } ownerId)
            {
                NpgsqlBatchCommand first = db.CreateFirstCommand(DeviceSessionSql.RevokeDeviceSessionOwned);
                _ = first.Parameters.AddWithValue(organizationId.Value);
                _ = first.Parameters.AddWithValue(sessionId.Value);
                _ = first.Parameters.AddWithValue(ownerId.Value);
                _ = first.Parameters.AddWithValue((short)reason);
                _ = first.Parameters.AddWithValue(nowUtc);
                affected = await db.ExecuteFirstNonQueryAsync(ct).ConfigureAwait(false);
            }
            else
            {
                NpgsqlBatchCommand first = db.CreateFirstCommand(DeviceSessionSql.RevokeDeviceSessionAnyOwner);
                _ = first.Parameters.AddWithValue(organizationId.Value);
                _ = first.Parameters.AddWithValue(sessionId.Value);
                _ = first.Parameters.AddWithValue((short)reason);
                _ = first.Parameters.AddWithValue(nowUtc);
                affected = await db.ExecuteFirstNonQueryAsync(ct).ConfigureAwait(false);
            }

            if (affected == 0)
            {
                return false;
            }

            using (NpgsqlCommand delLookup = new(DeviceSessionSql.DeleteTokenLookupBySession, db.Connection, db.Transaction))
            {
                _ = delLookup.Parameters.AddWithValue(organizationId.Value);
                _ = delLookup.Parameters.AddWithValue(sessionId.Value);
                _ = await delLookup.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await AuditLogWriter.InsertAuditLogAsync(db, organizationId, auditEntry, ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return true;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DeviceSessionRecord>> ListActiveDeviceSessionsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        DateTimeOffset nowUtc,
        int limit,
        CancellationToken ct = default)
    {
        int clampedLimit = Math.Clamp(limit, 1, 500);
        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = db.CreateFirstCommand(DeviceSessionSql.ListActiveDeviceSessions);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(memberId.Value);
            _ = first.Parameters.AddWithValue(nowUtc);
            _ = first.Parameters.AddWithValue(clampedLimit);

            List<DeviceSessionRecord> sessions = [];
            NpgsqlDataReader reader = await db.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    sessions.Add(await IdentityDataReaderMapper.ReadDeviceSessionAsync(reader, ct).ConfigureAwait(false));
                }
            }

            return sessions;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DeviceSessionId>> RevokeAllMemberSessionsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        SessionRevokeReason reason,
        DateTimeOffset nowUtc,
        AuditLogEntry auditEntry,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(auditEntry);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<DeviceSessionId> revokedIds = await DeviceSessionRevocation.RevokeAllSessionsCoreAsync(db, organizationId, memberId, reason, nowUtc, ct)
                .ConfigureAwait(false);
            await AuditLogWriter.InsertAuditLogAsync(db, organizationId, auditEntry, ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return revokedIds;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DeviceSessionId>> RevokeOtherMemberSessionsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        DeviceSessionId keepSessionId,
        SessionRevokeReason reason,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<DeviceSessionId> revokedIds = [];
            {
                NpgsqlBatchCommand first = db.CreateFirstCommand(DeviceSessionSql.RevokeOtherMemberSessions);
                _ = first.Parameters.AddWithValue(organizationId.Value);
                _ = first.Parameters.AddWithValue(memberId.Value);
                _ = first.Parameters.AddWithValue(keepSessionId.Value);
                _ = first.Parameters.AddWithValue((short)reason);
                _ = first.Parameters.AddWithValue(nowUtc);

                NpgsqlDataReader reader = await db.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        revokedIds.Add(new DeviceSessionId(reader.GetGuid(0)));
                    }
                }
            }

            await DeviceSessionRevocation
                .DeleteTokenLookupsAsync(db, organizationId, DeviceSessionRevocation.ToGuids(revokedIds), ct)
                .ConfigureAwait(false);

            await db.CommitAsync(ct).ConfigureAwait(false);
            return revokedIds;
        }
    }

    /// <inheritdoc />
    public async Task<DeviceSessionRecord> CompletePasswordSignInAsync(
        OrganizationId organizationId,
        MemberId memberId,
        bool activateMember,
        DeviceSessionRecord newSession,
        AuditLogEntry auditEntry,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(newSession);
        ArgumentNullException.ThrowIfNull(auditEntry);

        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            if (activateMember)
            {
                NpgsqlBatchCommand first = db.CreateFirstCommand(DeviceSessionSql.ActivateMember);
                _ = first.Parameters.AddWithValue(organizationId.Value);
                _ = first.Parameters.AddWithValue(memberId.Value);
                _ = first.Parameters.AddWithValue((short)MemberStatus.Active);
                _ = first.Parameters.AddWithValue(newSession.LastSeenAt);
                _ = await db.ExecuteFirstNonQueryAsync(ct).ConfigureAwait(false);
            }
            else
            {
                NpgsqlBatchCommand first = db.CreateFirstCommand(DeviceSessionSql.UpdateMemberLastSeen);
                _ = first.Parameters.AddWithValue(organizationId.Value);
                _ = first.Parameters.AddWithValue(memberId.Value);
                _ = first.Parameters.AddWithValue(newSession.LastSeenAt);
                _ = await db.ExecuteFirstNonQueryAsync(ct).ConfigureAwait(false);
            }

            await InsertSessionAndLookupAsync(db, organizationId, newSession, ct).ConfigureAwait(false);
            await AuditLogWriter.InsertAuditLogAsync(db, organizationId, auditEntry, ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return newSession;
        }
    }

    private static async Task InsertSessionAndLookupAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        DeviceSessionRecord newSession,
        CancellationToken ct)
    {
        List<Guid> replacedIds = [];
        using (NpgsqlCommand revokeExisting = new(DeviceSessionSql.RevokeExistingActiveDeviceSession, db.Connection, db.Transaction))
        {
            _ = revokeExisting.Parameters.AddWithValue(organizationId.Value);
            _ = revokeExisting.Parameters.AddWithValue(newSession.MemberId.Value);
            _ = revokeExisting.Parameters.AddWithValue(newSession.DeviceId);
            _ = revokeExisting.Parameters.AddWithValue(newSession.CreatedAt);
            _ = revokeExisting.Parameters.AddWithValue((short)SessionRevokeReason.UserSignOut);

            NpgsqlDataReader reader = await revokeExisting.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    replacedIds.Add(reader.GetGuid(0));
                }
            }
        }

        await DeviceSessionRevocation.DeleteTokenLookupsAsync(db, organizationId, replacedIds, ct).ConfigureAwait(false);

        using (NpgsqlCommand insertCmd = new(DeviceSessionSql.InsertDeviceSession, db.Connection, db.Transaction))
        {
            _ = insertCmd.Parameters.AddWithValue(organizationId.Value);
            _ = insertCmd.Parameters.AddWithValue(newSession.Id.Value);
            _ = insertCmd.Parameters.AddWithValue(newSession.MemberId.Value);
            _ = insertCmd.Parameters.AddWithValue(newSession.DeviceId);
            _ = insertCmd.Parameters.AddWithValue(newSession.DeviceName);
            _ = insertCmd.Parameters.AddWithValue(newSession.TokenHash);
            _ = insertCmd.Parameters.AddWithValue(newSession.CreatedAt);
            _ = insertCmd.Parameters.AddWithValue(newSession.LastSeenAt);
            _ = insertCmd.Parameters.AddWithValue(newSession.IdleExpiresAt);
            _ = insertCmd.Parameters.AddWithValue(newSession.AbsoluteExpiresAt);
            _ = insertCmd.Parameters.AddWithValue(newSession.RevocationEpoch);
            _ = await insertCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        using NpgsqlCommand lookupCmd = new(DeviceSessionSql.InsertTokenLookup, db.Connection, db.Transaction);
        _ = lookupCmd.Parameters.AddWithValue(newSession.TokenHash);
        _ = lookupCmd.Parameters.AddWithValue(organizationId.Value);
        _ = lookupCmd.Parameters.AddWithValue(newSession.Id.Value);
        _ = await lookupCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
