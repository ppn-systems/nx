// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Sessions;
using Nx.Infrastructure.Persistence.Identity.Audit;
using Nx.Infrastructure.Persistence.Identity.Sessions;

namespace Nx.Infrastructure.Persistence.Identity.Organizations;

/// <summary>
/// PostgreSQL implementation of <see cref="IOrganizationStore"/> using hand-written AOT-safe Npgsql commands
/// and transaction-scoped <c>FORCE ROW LEVEL SECURITY</c> via <see cref="OrganizationDbSession"/>.
/// </summary>
public sealed class PostgresOrganizationStore : IOrganizationStore
{
    private const string SlugConstraint = "organization_slug_key";

    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresOrganizationStore"/>.</summary>
    public PostgresOrganizationStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<OrganizationRecord?> GetOrganizationAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        NpgsqlConnection conn = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OrganizationSql.GetOrganizationById, conn);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);

            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                return await reader.ReadAsync(ct).ConfigureAwait(false)
                    ? await IdentityDataReaderMapper.ReadOrganizationAsync(reader, ct).ConfigureAwait(false)
                    : null;
            }
        }
    }

    /// <inheritdoc />
    public async Task<OrganizationRecord?> GetOrganizationBySlugAsync(string slug, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(slug))
        {
            return null;
        }

        NpgsqlConnection conn = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OrganizationSql.GetOrganizationBySlug, conn);
            _ = cmd.Parameters.AddWithValue(slug.Trim());

            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                return await reader.ReadAsync(ct).ConfigureAwait(false)
                    ? await IdentityDataReaderMapper.ReadOrganizationAsync(reader, ct).ConfigureAwait(false)
                    : null;
            }
        }
    }

    /// <inheritdoc />
    public async Task UpsertOrganizationAsync(OrganizationRecord organization, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(organization);

        NpgsqlConnection conn = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OrganizationSql.UpsertOrganization, conn);
            _ = cmd.Parameters.AddWithValue(organization.Id.Value);
            _ = cmd.Parameters.AddWithValue(organization.Slug);
            _ = cmd.Parameters.AddWithValue(organization.Name);
            _ = cmd.Parameters.AddWithValue((short)organization.Status);
            _ = cmd.Parameters.AddWithValue(organization.PermissionEpoch);
            _ = cmd.Parameters.AddWithValue((object?)organization.HomeWebSocketUrl ?? DBNull.Value);
            _ = cmd.Parameters.AddWithValue(organization.CreatedAt);
            _ = cmd.Parameters.AddWithValue(organization.ChatReceiptsEnabled);
            try
            {
                _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation
                && string.Equals(ex.ConstraintName, SlugConstraint, StringComparison.Ordinal))
            {
                // Another organization took the slug first; its record stands.
            }
        }
    }

    /// <inheritdoc />
    public Task<SessionResumeSnapshot?> LoadSessionResumeSnapshotAsync(
        OrganizationId organizationId,
        DeviceSessionId sessionId,
        CancellationToken ct = default)
        => SessionResumeSnapshotQuery.ReadAsync(_dataSource, organizationId, sessionId, ct);

    /// <inheritdoc />
    public async Task<SignInRulesWrite> SetSignInRulesAsync(
        OrganizationId organizationId,
        SignInRules rules,
        int expectedVersion,
        Func<SignInRules, AuditLogEntry> audit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(audit);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            SignInRules previous;
            int version;
            using (NpgsqlCommand read = new(OrganizationSql.LockSignInRules, db.Connection, db.Transaction))
            {
                _ = read.Parameters.AddWithValue(organizationId.Value);
                NpgsqlDataReader reader = await read.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        return SignInRulesWrite.NotFound;
                    }

                    previous = new SignInRules(reader.GetInt16(0), reader.GetInt16(1), reader.GetInt16(2), reader.GetInt16(3));
                    version = reader.GetInt32(4);
                }
            }

            if (version != expectedVersion)
            {
                return SignInRulesWrite.Stale;
            }

            if (previous == rules)
            {
                return SignInRulesWrite.Saved;
            }

            using (NpgsqlCommand update = new(OrganizationSql.UpdateSignInRules, db.Connection, db.Transaction))
            {
                _ = update.Parameters.AddWithValue(organizationId.Value);
                _ = update.Parameters.AddWithValue((short)rules.MinPasswordLength);
                _ = update.Parameters.AddWithValue((short)rules.SessionIdleDays);
                _ = update.Parameters.AddWithValue((short)rules.SessionMaxDays);
                _ = update.Parameters.AddWithValue((short)rules.MaxDevices);
                _ = update.Parameters.AddWithValue(expectedVersion);
                _ = await update.ExecuteScalarAsync(ct).ConfigureAwait(false);
            }

            using (NpgsqlCommand shorten = new(DeviceSessionSql.ShortenOrganizationSessions, db.Connection, db.Transaction))
            {
                _ = shorten.Parameters.AddWithValue(organizationId.Value);
                _ = shorten.Parameters.AddWithValue(rules.SessionIdleDays);
                _ = shorten.Parameters.AddWithValue(rules.SessionMaxDays);
                _ = await shorten.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await AuditLogWriter.InsertAuditLogAsync(db, organizationId, audit(previous), ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return SignInRulesWrite.Saved;
        }
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetChatReceiptsEnabledAsync(
        OrganizationId organizationId,
        MemberId actorId,
        bool enabled,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            bool changed;
            using (NpgsqlCommand update = new(OrganizationSql.SetOrganizationChatReceipts, db.Connection, db.Transaction))
            {
                _ = update.Parameters.AddWithValue(organizationId.Value);
                _ = update.Parameters.AddWithValue(enabled);
                changed = await update.ExecuteScalarAsync(ct).ConfigureAwait(false) is not null;
            }

            if (changed)
            {
                await AuditLogWriter.InsertAuditLogAsync(
                    db,
                    organizationId,
                    AuditLogEntry.Create(
                        organizationId,
                        actorId,
                        enabled ? AuditAction.ChatReceiptsEnabled : AuditAction.ChatReceiptsDisabled,
                        nowUtc),
                    ct).ConfigureAwait(false);
                await db.CommitAsync(ct).ConfigureAwait(false);
                return OpStatus.Ok;
            }

            using NpgsqlCommand exists = new(OrganizationSql.OrganizationExists, db.Connection, db.Transaction);
            _ = exists.Parameters.AddWithValue(organizationId.Value);
            return await exists.ExecuteScalarAsync(ct).ConfigureAwait(false) is not null ? OpStatus.Ok : OpStatus.NotFound;
        }
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, OrganizationProfile? Changed)> RenameOrganizationAsync(
        OrganizationId organizationId,
        MemberId actorId,
        string name,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            OrganizationProfile? changed;
            using (NpgsqlCommand update = new(OrganizationSql.SetOrganizationName, db.Connection, db.Transaction))
            {
                _ = update.Parameters.AddWithValue(organizationId.Value);
                _ = update.Parameters.AddWithValue(name);
                changed = await ReadProfileAsync(update, ct).ConfigureAwait(false);
            }

            if (changed is null)
            {
                using NpgsqlCommand exists = new(OrganizationSql.OrganizationExists, db.Connection, db.Transaction);
                _ = exists.Parameters.AddWithValue(organizationId.Value);
                return await exists.ExecuteScalarAsync(ct).ConfigureAwait(false) is not null
                    ? (OpStatus.Ok, null)
                    : (OpStatus.NotFound, null);
            }

            await AuditLogWriter.InsertAuditLogAsync(
                db,
                organizationId,
                AuditLogEntry.Create(organizationId, actorId, AuditAction.OrganizationRenamed, nowUtc),
                ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return (OpStatus.Ok, changed);
        }
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, OrganizationProfile? Changed)> SetOrganizationLogoAsync(
        OrganizationId organizationId,
        MemberId actorId,
        StorageObjectId? logoObjectId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            OrganizationProfile? current;
            using (NpgsqlCommand read = new(OrganizationSql.LockOrganizationProfile, db.Connection, db.Transaction))
            {
                _ = read.Parameters.AddWithValue(organizationId.Value);
                current = await ReadProfileAsync(read, ct).ConfigureAwait(false);
            }

            if (current is null)
            {
                return (OpStatus.NotFound, null);
            }

            if (current.LogoObjectId == logoObjectId)
            {
                return (OpStatus.Ok, null);
            }

            if (logoObjectId is { } added)
            {
                using NpgsqlCommand check = new(OrganizationSql.LockCommittedLogoObject, db.Connection, db.Transaction);
                _ = check.Parameters.AddWithValue(organizationId.Value);
                _ = check.Parameters.AddWithValue(added.Value);
                if (await check.ExecuteScalarAsync(ct).ConfigureAwait(false) is null)
                {
                    return (OpStatus.Invalid, null);
                }
            }

            using (NpgsqlCommand update = new(OrganizationSql.SetOrganizationLogo, db.Connection, db.Transaction))
            {
                _ = update.Parameters.AddWithValue(organizationId.Value);
                _ = update.Parameters.AddWithValue(logoObjectId is { } logo ? logo.Value : DBNull.Value);
                _ = await update.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            if (current.LogoObjectId is { } replaced)
            {
                using NpgsqlCommand queue = new(OrganizationSql.QueueLogoObjectDeletion, db.Connection, db.Transaction);
                _ = queue.Parameters.AddWithValue(organizationId.Value);
                _ = queue.Parameters.AddWithValue(replaced.Value);
                _ = queue.Parameters.AddWithValue(nowUtc);
                _ = await queue.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await AuditLogWriter.InsertAuditLogAsync(
                db,
                organizationId,
                AuditLogEntry.Create(organizationId, actorId, AuditAction.OrganizationLogoChanged, nowUtc),
                ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return (OpStatus.Ok, current with { LogoObjectId = logoObjectId });
        }
    }

    private static async Task<OrganizationProfile?> ReadProfileAsync(NpgsqlCommand command, CancellationToken ct)
    {
        NpgsqlDataReader reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                return null;
            }

            return new OrganizationProfile(
                reader.GetString(0),
                await reader.IsDBNullAsync(1, ct).ConfigureAwait(false) ? null : new StorageObjectId(reader.GetGuid(1)));
        }
    }
}
