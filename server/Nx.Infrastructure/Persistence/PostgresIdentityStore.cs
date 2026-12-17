// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Abstractions.Persistence;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Infrastructure.Persistence;

/// <summary>
/// PostgreSQL implementation of <see cref="IIdentityStore"/> using hand-written AOT-safe Npgsql commands
/// and transaction-scoped <c>FORCE ROW LEVEL SECURITY</c> via <see cref="OrganizationDbSession"/>.
/// </summary>
public sealed class PostgresIdentityStore : IIdentityStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresIdentityStore"/>.</summary>
    public PostgresIdentityStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<ExternalIdentityBinding?> FindExternalIdentityAsync(
        IdentityProviderKind provider,
        string issuerKey,
        string subject,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(issuerKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);

        OrganizationId organizationId;
        ExternalIdentityRecord? identity;

        NpgsqlConnection conn = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(IdentitySql.FindExternalIdentity, conn);
            _ = cmd.Parameters.AddWithValue((short)provider);
            _ = cmd.Parameters.AddWithValue(issuerKey);
            _ = cmd.Parameters.AddWithValue(subject);

            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    return null;
                }

                organizationId = new OrganizationId(reader.GetGuid(3));
                identity = new ExternalIdentityRecord
                {
                    Provider = (IdentityProviderKind)reader.GetInt16(0),
                    IssuerKey = reader.GetString(1),
                    Subject = reader.GetString(2),
                    OrganizationId = organizationId,
                    MemberId = new MemberId(reader.GetGuid(4)),
                    BoundAt = await reader.GetFieldValueAsync<DateTimeOffset>(5, ct).ConfigureAwait(false),
                    LastSeenAt = await reader.GetFieldValueAsync<DateTimeOffset>(6, ct).ConfigureAwait(false),
                };
            }
        }

        OrganizationRecord? organization = await this.GetOrganizationAsync(organizationId, ct).ConfigureAwait(false);
        if (organization is null)
        {
            return null;
        }

        MemberRecord? member = await this.GetMemberAsync(organizationId, identity.MemberId, ct).ConfigureAwait(false);
        if (member is null)
        {
            return null;
        }

        return new ExternalIdentityBinding(identity, organization, member);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OrganizationRecord>> ListCandidateOrganizationsForSignInAsync(
        IdentityProviderKind provider,
        string? googleHostedDomain,
        string? entraTenantId,
        string? slugHint,
        CancellationToken ct = default)
    {
        _ = provider;
        _ = googleHostedDomain;
        _ = entraTenantId;

        NpgsqlConnection conn = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            bool hasSlug = !string.IsNullOrWhiteSpace(slugHint);
            using NpgsqlCommand cmd = new(
                hasSlug ? IdentitySql.ListOrganizationsBySlugHint : IdentitySql.ListCandidateOrganizations,
                conn);

            if (hasSlug)
            {
                _ = cmd.Parameters.AddWithValue(slugHint!.Trim());
            }

            List<OrganizationRecord> list = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    list.Add(await ReadOrganizationAsync(reader, ct).ConfigureAwait(false));
                }
            }

            return list;
        }
    }

    /// <inheritdoc />
    public async Task<OrganizationRecord?> GetOrganizationAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        NpgsqlConnection conn = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(IdentitySql.GetOrganizationById, conn);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);

            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                return await reader.ReadAsync(ct).ConfigureAwait(false)
                    ? await ReadOrganizationAsync(reader, ct).ConfigureAwait(false)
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
            using NpgsqlCommand cmd = new(IdentitySql.GetOrganizationBySlug, conn);
            _ = cmd.Parameters.AddWithValue(slug.Trim());

            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                return await reader.ReadAsync(ct).ConfigureAwait(false)
                    ? await ReadOrganizationAsync(reader, ct).ConfigureAwait(false)
                    : null;
            }
        }
    }

    /// <inheritdoc />
    public async Task<MemberRecord?> FindMemberByEmailAsync(
        OrganizationId organizationId,
        string normalizedEmail,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(normalizedEmail);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(IdentitySql.FindMemberByEmail, db.Connection, db.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(normalizedEmail);

            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                return await reader.ReadAsync(ct).ConfigureAwait(false)
                    ? await ReadMemberAsync(reader, ct).ConfigureAwait(false)
                    : null;
            }
        }
    }

    /// <inheritdoc />
    public async Task<DeviceSessionTokenMatch?> ResolveSessionByTokenHashAsync(byte[] tokenHash, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tokenHash);

        NpgsqlConnection conn = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(IdentitySql.ResolveSessionByTokenHash, conn);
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
    public async Task<MemberRecord?> GetMemberAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(IdentitySql.GetMember, db.Connection, db.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(memberId.Value);

            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                return await reader.ReadAsync(ct).ConfigureAwait(false)
                    ? await ReadMemberAsync(reader, ct).ConfigureAwait(false)
                    : null;
            }
        }
    }

    /// <inheritdoc />
    public async Task<AccountInviteRecord?> FindPendingInviteByEmailAsync(
        OrganizationId organizationId,
        string normalizedEmail,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(normalizedEmail);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(IdentitySql.FindPendingInviteByEmail, db.Connection, db.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(normalizedEmail);
            _ = cmd.Parameters.AddWithValue(nowUtc);

            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    return null;
                }

                return new AccountInviteRecord
                {
                    OrganizationId = new OrganizationId(reader.GetGuid(0)),
                    Id = new InviteId(reader.GetGuid(1)),
                    MemberId = new MemberId(reader.GetGuid(2)),
                    EmailNormalized = reader.GetString(3),
                    TokenHash = await reader.GetFieldValueAsync<byte[]>(4, ct).ConfigureAwait(false),
                    ExpiresAt = await reader.GetFieldValueAsync<DateTimeOffset>(5, ct).ConfigureAwait(false),
                    ConsumedAt = await reader.IsDBNullAsync(6, ct).ConfigureAwait(false)
                        ? null
                        : await reader.GetFieldValueAsync<DateTimeOffset>(6, ct).ConfigureAwait(false),
                    CreatedBy = new MemberId(reader.GetGuid(7)),
                    CreatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(8, ct).ConfigureAwait(false),
                };
            }
        }
    }

    /// <inheritdoc />
    public async Task<DeviceSessionRecord> CompleteFirstSignInFromInviteAsync(
        OrganizationId organizationId,
        InviteId inviteId,
        ExternalIdentityRecord identity,
        DeviceSessionRecord newSession,
        AuditLogEntry auditEntry,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(newSession);
        ArgumentNullException.ThrowIfNull(auditEntry);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using (NpgsqlCommand consumeCmd = new(IdentitySql.ConsumeInvite, db.Connection, db.Transaction))
            {
                _ = consumeCmd.Parameters.AddWithValue(organizationId.Value);
                _ = consumeCmd.Parameters.AddWithValue(inviteId.Value);
                _ = consumeCmd.Parameters.AddWithValue(newSession.CreatedAt);
                int affected = await consumeCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                if (affected != 1)
                {
                    throw new InvalidOperationException("Invite was already consumed or does not exist in organization.");
                }
            }

            using (NpgsqlCommand activateCmd = new(IdentitySql.ActivateMember, db.Connection, db.Transaction))
            {
                _ = activateCmd.Parameters.AddWithValue(organizationId.Value);
                _ = activateCmd.Parameters.AddWithValue(identity.MemberId.Value);
                _ = activateCmd.Parameters.AddWithValue((short)MemberStatus.Active);
                _ = activateCmd.Parameters.AddWithValue(newSession.CreatedAt);
                _ = await activateCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            using (NpgsqlCommand idCmd = new(IdentitySql.InsertExternalIdentity, db.Connection, db.Transaction))
            {
                _ = idCmd.Parameters.AddWithValue((short)identity.Provider);
                _ = idCmd.Parameters.AddWithValue(identity.IssuerKey);
                _ = idCmd.Parameters.AddWithValue(identity.Subject);
                _ = idCmd.Parameters.AddWithValue(organizationId.Value);
                _ = idCmd.Parameters.AddWithValue(identity.MemberId.Value);
                _ = idCmd.Parameters.AddWithValue(identity.BoundAt);
                _ = idCmd.Parameters.AddWithValue(identity.LastSeenAt);
                _ = await idCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await InsertSessionAndLookupAsync(db, organizationId, newSession, ct).ConfigureAwait(false);
            await InsertAuditLogAsync(db, organizationId, auditEntry, ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return newSession;
        }
    }

    /// <inheritdoc />
    public async Task<DeviceSessionRecord> CreateOrReplaceDeviceSessionAsync(
        OrganizationId organizationId,
        ExternalIdentityRecord updatedIdentity,
        DeviceSessionRecord newSession,
        AuditLogEntry auditEntry,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(updatedIdentity);
        ArgumentNullException.ThrowIfNull(newSession);
        ArgumentNullException.ThrowIfNull(auditEntry);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using (NpgsqlCommand touchCmd = new(IdentitySql.TouchExternalIdentityAndMember, db.Connection, db.Transaction))
            {
                _ = touchCmd.Parameters.AddWithValue((short)updatedIdentity.Provider);
                _ = touchCmd.Parameters.AddWithValue(updatedIdentity.IssuerKey);
                _ = touchCmd.Parameters.AddWithValue(updatedIdentity.Subject);
                _ = touchCmd.Parameters.AddWithValue(organizationId.Value);
                _ = touchCmd.Parameters.AddWithValue(updatedIdentity.LastSeenAt);
                _ = touchCmd.Parameters.AddWithValue(updatedIdentity.MemberId.Value);
                _ = await touchCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await InsertSessionAndLookupAsync(db, organizationId, newSession, ct).ConfigureAwait(false);
            await InsertAuditLogAsync(db, organizationId, auditEntry, ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return newSession;
        }
    }

    /// <inheritdoc />
    public async Task<DeviceSessionRecord?> GetDeviceSessionAsync(
        OrganizationId organizationId,
        DeviceSessionId sessionId,
        CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(IdentitySql.GetDeviceSession, db.Connection, db.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(sessionId.Value);

            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                return await reader.ReadAsync(ct).ConfigureAwait(false)
                    ? await ReadDeviceSessionAsync(reader, ct).ConfigureAwait(false)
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

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            byte[]? evictedRetired3 = null;
            using (NpgsqlCommand readExisting = new(IdentitySql.GetDeviceSession, db.Connection, db.Transaction))
            {
                _ = readExisting.Parameters.AddWithValue(organizationId.Value);
                _ = readExisting.Parameters.AddWithValue(sessionId.Value);
                NpgsqlDataReader existingReader = await readExisting.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (existingReader.ConfigureAwait(false))
                {
                    if (await existingReader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        evictedRetired3 = await existingReader.IsDBNullAsync(10, ct).ConfigureAwait(false)
                            ? null
                            : await existingReader.GetFieldValueAsync<byte[]>(10, ct).ConfigureAwait(false);
                    }
                }
            }

            DeviceSessionRecord? rotated;
            using (NpgsqlCommand rotateCmd = new(IdentitySql.RotateDeviceSessionToken, db.Connection, db.Transaction))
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
                        ? await ReadDeviceSessionAsync(reader, ct).ConfigureAwait(false)
                        : null;
                }
            }

            if (rotated is null)
            {
                return null;
            }

            if (evictedRetired3 is not null)
            {
                using NpgsqlCommand delCmd = new(IdentitySql.DeleteTokenLookupByHash, db.Connection, db.Transaction);
                _ = delCmd.Parameters.AddWithValue(organizationId.Value);
                _ = delCmd.Parameters.AddWithValue(sessionId.Value);
                _ = delCmd.Parameters.AddWithValue(evictedRetired3);
                _ = await delCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            using (NpgsqlCommand insertLookup = new(IdentitySql.InsertTokenLookup, db.Connection, db.Transaction))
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
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(IdentitySql.TouchDeviceSession, db.Connection, db.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(sessionId.Value);
            _ = cmd.Parameters.AddWithValue(nowUtc);
            _ = cmd.Parameters.AddWithValue(newIdleExpiresAt);
            _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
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

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            int affected;
            if (requiredOwnerMemberId is { } ownerId)
            {
                using NpgsqlCommand cmd = new(IdentitySql.RevokeDeviceSessionOwned, db.Connection, db.Transaction);
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(sessionId.Value);
                _ = cmd.Parameters.AddWithValue(ownerId.Value);
                _ = cmd.Parameters.AddWithValue((short)reason);
                _ = cmd.Parameters.AddWithValue(nowUtc);
                affected = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            else
            {
                using NpgsqlCommand cmd = new(IdentitySql.RevokeDeviceSessionAnyOwner, db.Connection, db.Transaction);
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(sessionId.Value);
                _ = cmd.Parameters.AddWithValue((short)reason);
                _ = cmd.Parameters.AddWithValue(nowUtc);
                affected = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            if (affected == 0)
            {
                return false;
            }

            using (NpgsqlCommand delLookup = new(IdentitySql.DeleteTokenLookupBySession, db.Connection, db.Transaction))
            {
                _ = delLookup.Parameters.AddWithValue(organizationId.Value);
                _ = delLookup.Parameters.AddWithValue(sessionId.Value);
                _ = await delLookup.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await InsertAuditLogAsync(db, organizationId, auditEntry, ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return true;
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
            List<DeviceSessionId> revokedIds = [];
            using (NpgsqlCommand cmd = new(IdentitySql.RevokeAllMemberSessions, db.Connection, db.Transaction))
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(memberId.Value);
                _ = cmd.Parameters.AddWithValue((short)reason);
                _ = cmd.Parameters.AddWithValue(nowUtc);

                NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        revokedIds.Add(new DeviceSessionId(reader.GetGuid(0)));
                    }
                }
            }

            for (int i = 0; i < revokedIds.Count; i++)
            {
                using NpgsqlCommand delLookup = new(IdentitySql.DeleteTokenLookupBySession, db.Connection, db.Transaction);
                _ = delLookup.Parameters.AddWithValue(organizationId.Value);
                _ = delLookup.Parameters.AddWithValue(revokedIds[i].Value);
                _ = await delLookup.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await InsertAuditLogAsync(db, organizationId, auditEntry, ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return revokedIds;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<(MemberId MemberId, DeviceSessionId SessionId)>> RevokeAllOrganizationSessionsAsync(
        OrganizationId organizationId,
        SessionRevokeReason reason,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<(MemberId MemberId, DeviceSessionId SessionId)> revoked = [];
            using (NpgsqlCommand cmd = new(IdentitySql.RevokeAllOrganizationSessions, db.Connection, db.Transaction))
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue((short)reason);
                _ = cmd.Parameters.AddWithValue(nowUtc);

                NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        revoked.Add((new MemberId(reader.GetGuid(0)), new DeviceSessionId(reader.GetGuid(1))));
                    }
                }
            }

            for (int i = 0; i < revoked.Count; i++)
            {
                using NpgsqlCommand delLookup = new(IdentitySql.DeleteTokenLookupBySession, db.Connection, db.Transaction);
                _ = delLookup.Parameters.AddWithValue(organizationId.Value);
                _ = delLookup.Parameters.AddWithValue(revoked[i].SessionId.Value);
                _ = await delLookup.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await db.CommitAsync(ct).ConfigureAwait(false);
            return revoked;
        }
    }

    /// <inheritdoc />
    public async Task UpsertOrganizationAsync(OrganizationRecord organization, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(organization);

        NpgsqlConnection conn = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(IdentitySql.UpsertOrganization, conn);
            _ = cmd.Parameters.AddWithValue(organization.Id.Value);
            _ = cmd.Parameters.AddWithValue(organization.Slug);
            _ = cmd.Parameters.AddWithValue(organization.Name);
            _ = cmd.Parameters.AddWithValue((short)organization.Status);
            _ = cmd.Parameters.AddWithValue(organization.PermissionEpoch);
            _ = cmd.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Text, ToStringArray(organization.AllowedGoogleDomains));
            _ = cmd.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Text, ToStringArray(organization.AllowedEntraTenants));
            _ = cmd.Parameters.AddWithValue(organization.AllowConsumerGoogle);
            _ = cmd.Parameters.AddWithValue((object?)organization.HomeWebSocketUrl ?? DBNull.Value);
            _ = cmd.Parameters.AddWithValue(organization.CreatedAt);
            _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task CreateInvitedMemberAsync(
        OrganizationId organizationId,
        MemberRecord member,
        AccountInviteRecord invite,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(member);
        ArgumentNullException.ThrowIfNull(invite);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            await InsertMemberRowAsync(db, organizationId, member, ct).ConfigureAwait(false);
            await InsertInviteRowAsync(db, organizationId, invite, ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task CreateProvisionedMemberAsync(
        OrganizationId organizationId,
        MemberRecord member,
        IReadOnlyList<MemberRoleAssignment> roleAssignments,
        AccountInviteRecord? optionalInvite,
        AuditLogEntry auditEntry,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(member);
        ArgumentNullException.ThrowIfNull(roleAssignments);
        ArgumentNullException.ThrowIfNull(auditEntry);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            await InsertMemberRowAsync(db, organizationId, member, ct).ConfigureAwait(false);

            for (int i = 0; i < roleAssignments.Count; i++)
            {
                MemberRoleAssignment assignment = roleAssignments[i];
                using NpgsqlCommand roleCmd = new(IdentitySql.InsertMemberRole, db.Connection, db.Transaction);
                _ = roleCmd.Parameters.AddWithValue(organizationId.Value);
                _ = roleCmd.Parameters.AddWithValue(member.Id.Value);
                _ = roleCmd.Parameters.AddWithValue(assignment.RoleId.Value);
                _ = roleCmd.Parameters.AddWithValue(member.CreatedAt);
                _ = roleCmd.Parameters.AddWithValue((object?)assignment.ExpiresAtUtc ?? DBNull.Value);
                _ = await roleCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            if (optionalInvite is not null)
            {
                await InsertInviteRowAsync(db, organizationId, optionalInvite, ct).ConfigureAwait(false);
            }

            await InsertAuditLogAsync(db, organizationId, auditEntry, ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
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

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            if (activateMember)
            {
                using NpgsqlCommand activateCmd = new(IdentitySql.ActivateMember, db.Connection, db.Transaction);
                _ = activateCmd.Parameters.AddWithValue(organizationId.Value);
                _ = activateCmd.Parameters.AddWithValue(memberId.Value);
                _ = activateCmd.Parameters.AddWithValue((short)MemberStatus.Active);
                _ = activateCmd.Parameters.AddWithValue(newSession.LastSeenAt);
                _ = await activateCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            else
            {
                using NpgsqlCommand touchCmd = new(IdentitySql.UpdateMemberLastSeen, db.Connection, db.Transaction);
                _ = touchCmd.Parameters.AddWithValue(organizationId.Value);
                _ = touchCmd.Parameters.AddWithValue(memberId.Value);
                _ = touchCmd.Parameters.AddWithValue(newSession.LastSeenAt);
                _ = await touchCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await InsertSessionAndLookupAsync(db, organizationId, newSession, ct).ConfigureAwait(false);
            await InsertAuditLogAsync(db, organizationId, auditEntry, ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return newSession;
        }
    }

    /// <inheritdoc />
    public async Task UpdateMemberPasswordAsync(
        OrganizationId organizationId,
        MemberId memberId,
        string newPasswordHash,
        bool mustChangePassword,
        AuditLogEntry auditEntry,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(newPasswordHash);
        ArgumentNullException.ThrowIfNull(auditEntry);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using (NpgsqlCommand cmd = new(IdentitySql.UpdateMemberPassword, db.Connection, db.Transaction))
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(memberId.Value);
                _ = cmd.Parameters.AddWithValue(newPasswordHash);
                _ = cmd.Parameters.AddWithValue(mustChangePassword);
                _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await InsertAuditLogAsync(db, organizationId, auditEntry, ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task EnsureSystemRolesSeededAsync(
        OrganizationId organizationId,
        IReadOnlyList<OrganizationRoleDefinition> systemRoles,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(systemRoles);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            for (int i = 0; i < systemRoles.Count; i++)
            {
                OrganizationRoleDefinition role = systemRoles[i];
                using NpgsqlCommand cmd = new(IdentitySql.EnsureSystemRole, db.Connection, db.Transaction);
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(role.Id.Value);
                _ = cmd.Parameters.AddWithValue(role.Slug);
                _ = cmd.Parameters.AddWithValue(role.DisplayName);
                _ = cmd.Parameters.AddWithValue(role.Priority);
                _ = cmd.Parameters.AddWithValue((short)role.AuthorityTier);
                _ = cmd.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Text, ToStringArray(role.Permissions));
                _ = cmd.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Text, ToStringArray(role.Inherits));
                _ = cmd.Parameters.AddWithValue(role.CreatedAt);
                _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await db.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OrganizationRoleDefinition>> ListOrganizationRolesAsync(
        OrganizationId organizationId,
        CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(IdentitySql.ListOrganizationRoles, db.Connection, db.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);

            List<OrganizationRoleDefinition> roles = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    roles.Add(await ReadRoleDefinitionAsync(reader, ct).ConfigureAwait(false));
                }
            }

            return roles;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<MemberAssignedRole>> ListMemberRoleAssignmentsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(IdentitySql.ListMemberRoleAssignments, db.Connection, db.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(memberId.Value);

            List<MemberAssignedRole> assignments = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    OrganizationRoleDefinition role = await ReadRoleDefinitionAsync(reader, ct).ConfigureAwait(false);
                    DateTimeOffset? expiresAt = await reader.IsDBNullAsync(10, ct).ConfigureAwait(false)
                        ? null
                        : await reader.GetFieldValueAsync<DateTimeOffset>(10, ct).ConfigureAwait(false);
                    assignments.Add(new MemberAssignedRole(role, expiresAt));
                }
            }

            return assignments;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<MemberId>> ListMembersByRolesAsync(
        OrganizationId organizationId,
        IReadOnlyList<RoleId> roleIds,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(roleIds);

        if (roleIds.Count == 0)
        {
            return [];
        }

        Guid[] rawIds = new Guid[roleIds.Count];
        for (int i = 0; i < roleIds.Count; i++)
        {
            rawIds[i] = roleIds[i].Value;
        }

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(IdentitySql.ListMembersByRoles, db.Connection, db.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Uuid, rawIds);
            _ = cmd.Parameters.AddWithValue(nowUtc);

            List<MemberId> members = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    members.Add(new MemberId(reader.GetGuid(0)));
                }
            }

            return members;
        }
    }

    /// <inheritdoc />
    public async Task<int> UpdateMemberRoleSummaryAndBumpEpochAsync(
        OrganizationId organizationId,
        MemberId memberId,
        OrganizationRole summaryRole,
        OrganizationCapabilities summaryCapabilities,
        CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(IdentitySql.UpdateMemberRoleSummaryAndEpoch, db.Connection, db.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(memberId.Value);
            _ = cmd.Parameters.AddWithValue((short)summaryRole);
            _ = cmd.Parameters.AddWithValue((int)summaryCapabilities);
            object? epochObj = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return epochObj is int epoch ? epoch : 1;
        }
    }

    /// <inheritdoc />
    public async Task<OrganizationRoleDefinition> UpsertOrganizationRoleAsync(
        OrganizationId organizationId,
        OrganizationRoleDefinition role,
        AuditLogEntry auditEntry,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(role);
        ArgumentNullException.ThrowIfNull(auditEntry);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            OrganizationRoleDefinition saved;
            using (NpgsqlCommand cmd = new(IdentitySql.UpsertCustomOrganizationRole, db.Connection, db.Transaction))
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(role.Id.Value);
                _ = cmd.Parameters.AddWithValue(role.Slug);
                _ = cmd.Parameters.AddWithValue(role.DisplayName);
                _ = cmd.Parameters.AddWithValue(role.Priority);
                _ = cmd.Parameters.AddWithValue((short)role.AuthorityTier);
                _ = cmd.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Text, ToStringArray(role.Permissions));
                _ = cmd.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Text, ToStringArray(role.Inherits));
                _ = cmd.Parameters.AddWithValue(role.CreatedAt);

                NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        throw new InvalidOperationException($"System role '{role.Slug}' cannot be overwritten.");
                    }

                    saved = await ReadRoleDefinitionAsync(reader, ct).ConfigureAwait(false);
                }
            }

            await InsertAuditLogAsync(db, organizationId, auditEntry, ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return saved;
        }
    }

    /// <inheritdoc />
    public async Task<bool> DeleteCustomOrganizationRoleAsync(
        OrganizationId organizationId,
        string slug,
        AuditLogEntry auditEntry,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);
        ArgumentNullException.ThrowIfNull(auditEntry);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            int affected;
            using (NpgsqlCommand cmd = new(IdentitySql.DeleteCustomOrganizationRole, db.Connection, db.Transaction))
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(slug);
                affected = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            if (affected == 0)
            {
                return false;
            }

            await InsertAuditLogAsync(db, organizationId, auditEntry, ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return true;
        }
    }

    /// <inheritdoc />
    public async Task<int> SetMemberRolesAsync(
        OrganizationId organizationId,
        MemberId targetMemberId,
        IReadOnlyList<MemberRoleAssignment> roleAssignments,
        OrganizationRole summaryRole,
        OrganizationCapabilities summaryCapabilities,
        AuditLogEntry auditEntry,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(roleAssignments);
        ArgumentNullException.ThrowIfNull(auditEntry);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using (NpgsqlCommand delCmd = new(IdentitySql.DeleteMemberRoles, db.Connection, db.Transaction))
            {
                _ = delCmd.Parameters.AddWithValue(organizationId.Value);
                _ = delCmd.Parameters.AddWithValue(targetMemberId.Value);
                _ = await delCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            for (int i = 0; i < roleAssignments.Count; i++)
            {
                MemberRoleAssignment assignment = roleAssignments[i];
                using NpgsqlCommand insCmd = new(IdentitySql.InsertMemberRole, db.Connection, db.Transaction);
                _ = insCmd.Parameters.AddWithValue(organizationId.Value);
                _ = insCmd.Parameters.AddWithValue(targetMemberId.Value);
                _ = insCmd.Parameters.AddWithValue(assignment.RoleId.Value);
                _ = insCmd.Parameters.AddWithValue(auditEntry.CreatedAt);
                _ = insCmd.Parameters.AddWithValue((object?)assignment.ExpiresAtUtc ?? DBNull.Value);
                _ = await insCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            int newEpoch;
            using (NpgsqlCommand sumCmd = new(IdentitySql.UpdateMemberRoleSummaryAndEpoch, db.Connection, db.Transaction))
            {
                _ = sumCmd.Parameters.AddWithValue(organizationId.Value);
                _ = sumCmd.Parameters.AddWithValue(targetMemberId.Value);
                _ = sumCmd.Parameters.AddWithValue((short)summaryRole);
                _ = sumCmd.Parameters.AddWithValue((int)summaryCapabilities);
                object? epochObj = await sumCmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
                newEpoch = epochObj is int epoch ? epoch : 1;
            }

            await InsertAuditLogAsync(db, organizationId, auditEntry, ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return newEpoch;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AuditLogEntry>> ListAuditLogsAsync(
        OrganizationId organizationId,
        int limit,
        CancellationToken ct = default)
    {
        int clampedLimit = Math.Clamp(limit, 1, 500);
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(IdentitySql.ListAuditLogs, db.Connection, db.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(clampedLimit);

            List<AuditLogEntry> entries = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    entries.Add(new AuditLogEntry
                    {
                        OrganizationId = new OrganizationId(reader.GetGuid(0)),
                        Id = reader.GetGuid(1),
                        ActorMemberId = await reader.IsDBNullAsync(2, ct).ConfigureAwait(false)
                            ? null
                            : new MemberId(reader.GetGuid(2)),
                        TargetMemberId = await reader.IsDBNullAsync(3, ct).ConfigureAwait(false)
                            ? null
                            : new MemberId(reader.GetGuid(3)),
                        TargetSessionId = await reader.IsDBNullAsync(4, ct).ConfigureAwait(false)
                            ? null
                            : new DeviceSessionId(reader.GetGuid(4)),
                        Action = (AuditActionKind)reader.GetInt16(5),
                        DetailJson = await reader.IsDBNullAsync(6, ct).ConfigureAwait(false)
                            ? null
                            : reader.GetString(6),
                        CreatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(7, ct).ConfigureAwait(false),
                    });
                }
            }

            return entries;
        }
    }

    private static async Task InsertSessionAndLookupAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        DeviceSessionRecord newSession,
        CancellationToken ct)
    {
        List<Guid> replacedIds = [];
        using (NpgsqlCommand revokeExisting = new(IdentitySql.RevokeExistingActiveDeviceSession, db.Connection, db.Transaction))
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

        for (int i = 0; i < replacedIds.Count; i++)
        {
            using NpgsqlCommand delLookup = new(IdentitySql.DeleteTokenLookupBySession, db.Connection, db.Transaction);
            _ = delLookup.Parameters.AddWithValue(organizationId.Value);
            _ = delLookup.Parameters.AddWithValue(replacedIds[i]);
            _ = await delLookup.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        using (NpgsqlCommand insertCmd = new(IdentitySql.InsertDeviceSession, db.Connection, db.Transaction))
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

        using NpgsqlCommand lookupCmd = new(IdentitySql.InsertTokenLookup, db.Connection, db.Transaction);
        _ = lookupCmd.Parameters.AddWithValue(newSession.TokenHash);
        _ = lookupCmd.Parameters.AddWithValue(organizationId.Value);
        _ = lookupCmd.Parameters.AddWithValue(newSession.Id.Value);
        _ = await lookupCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task InsertAuditLogAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        AuditLogEntry auditEntry,
        CancellationToken ct)
    {
        using NpgsqlCommand auditCmd = new(IdentitySql.InsertAuditLog, db.Connection, db.Transaction);
        _ = auditCmd.Parameters.AddWithValue(organizationId.Value);
        _ = auditCmd.Parameters.AddWithValue(auditEntry.Id);
        _ = auditCmd.Parameters.AddWithValue(auditEntry.ActorMemberId is { } actor ? actor.Value : DBNull.Value);
        _ = auditCmd.Parameters.AddWithValue(auditEntry.TargetMemberId is { } target ? target.Value : DBNull.Value);
        _ = auditCmd.Parameters.AddWithValue(auditEntry.TargetSessionId is { } sess ? sess.Value : DBNull.Value);
        _ = auditCmd.Parameters.AddWithValue((short)auditEntry.Action);
        _ = auditCmd.Parameters.AddWithValue((object?)auditEntry.DetailJson ?? DBNull.Value);
        _ = auditCmd.Parameters.AddWithValue(auditEntry.CreatedAt);
        _ = await auditCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task InsertMemberRowAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        MemberRecord member,
        CancellationToken ct)
    {
        using NpgsqlCommand memberCmd = new(IdentitySql.CreateInvitedMember, db.Connection, db.Transaction);
        _ = memberCmd.Parameters.AddWithValue(organizationId.Value);
        _ = memberCmd.Parameters.AddWithValue(member.Id.Value);
        _ = memberCmd.Parameters.AddWithValue(member.DisplayName);
        _ = memberCmd.Parameters.AddWithValue((object?)member.EmailNormalized ?? DBNull.Value);
        _ = memberCmd.Parameters.AddWithValue((object?)member.PasswordHash ?? DBNull.Value);
        _ = memberCmd.Parameters.AddWithValue(member.MustChangePassword);
        _ = memberCmd.Parameters.AddWithValue(member.PermissionEpoch);
        _ = memberCmd.Parameters.AddWithValue((short)member.Role);
        _ = memberCmd.Parameters.AddWithValue((int)member.Capabilities);
        _ = memberCmd.Parameters.AddWithValue((short)member.Status);
        _ = memberCmd.Parameters.AddWithValue(member.CreatedAt);
        _ = await memberCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task InsertInviteRowAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        AccountInviteRecord invite,
        CancellationToken ct)
    {
        using NpgsqlCommand inviteCmd = new(IdentitySql.CreateAccountInvite, db.Connection, db.Transaction);
        _ = inviteCmd.Parameters.AddWithValue(organizationId.Value);
        _ = inviteCmd.Parameters.AddWithValue(invite.Id.Value);
        _ = inviteCmd.Parameters.AddWithValue(invite.MemberId.Value);
        _ = inviteCmd.Parameters.AddWithValue(invite.EmailNormalized);
        _ = inviteCmd.Parameters.AddWithValue(invite.TokenHash);
        _ = inviteCmd.Parameters.AddWithValue(invite.ExpiresAt);
        _ = inviteCmd.Parameters.AddWithValue(invite.CreatedBy.Value);
        _ = inviteCmd.Parameters.AddWithValue(invite.CreatedAt);
        _ = await inviteCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task<OrganizationRoleDefinition> ReadRoleDefinitionAsync(NpgsqlDataReader reader, CancellationToken ct)
        => new()
        {
            OrganizationId = new OrganizationId(reader.GetGuid(0)),
            Id = new RoleId(reader.GetGuid(1)),
            Slug = reader.GetString(2),
            DisplayName = reader.GetString(3),
            Priority = reader.GetInt16(4),
            AuthorityTier = (TransportAuthorityTier)reader.GetInt16(5),
            IsSystem = reader.GetBoolean(6),
            Permissions = await reader.GetFieldValueAsync<string[]>(7, ct).ConfigureAwait(false),
            Inherits = await reader.GetFieldValueAsync<string[]>(8, ct).ConfigureAwait(false),
            CreatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(9, ct).ConfigureAwait(false),
        };

    private static async Task<OrganizationRecord> ReadOrganizationAsync(NpgsqlDataReader reader, CancellationToken ct)
        => new()
        {
            Id = new OrganizationId(reader.GetGuid(0)),
            Slug = reader.GetString(1),
            Name = reader.GetString(2),
            Status = (OrganizationStatus)reader.GetInt16(3),
            PermissionEpoch = reader.GetInt32(4),
            AllowedGoogleDomains = await reader.GetFieldValueAsync<string[]>(5, ct).ConfigureAwait(false),
            AllowedEntraTenants = await reader.GetFieldValueAsync<string[]>(6, ct).ConfigureAwait(false),
            AllowConsumerGoogle = reader.GetBoolean(7),
            HomeWebSocketUrl = await reader.IsDBNullAsync(8, ct).ConfigureAwait(false)
                ? null
                : reader.GetString(8),
            CreatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(9, ct).ConfigureAwait(false),
        };

    private static async Task<MemberRecord> ReadMemberAsync(NpgsqlDataReader reader, CancellationToken ct)
        => new()
        {
            OrganizationId = new OrganizationId(reader.GetGuid(0)),
            Id = new MemberId(reader.GetGuid(1)),
            DisplayName = reader.GetString(2),
            EmailNormalized = await reader.IsDBNullAsync(3, ct).ConfigureAwait(false)
                ? null
                : reader.GetString(3),
            PasswordHash = await reader.IsDBNullAsync(4, ct).ConfigureAwait(false)
                ? null
                : reader.GetString(4),
            MustChangePassword = reader.GetBoolean(5),
            PermissionEpoch = reader.GetInt32(6),
            Role = (OrganizationRole)reader.GetInt16(7),
            Capabilities = (OrganizationCapabilities)reader.GetInt32(8),
            Status = (MemberStatus)reader.GetInt16(9),
            LastSeenAt = await reader.IsDBNullAsync(10, ct).ConfigureAwait(false)
                ? null
                : await reader.GetFieldValueAsync<DateTimeOffset>(10, ct).ConfigureAwait(false),
            CreatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(11, ct).ConfigureAwait(false),
        };

    private static async Task<DeviceSessionRecord> ReadDeviceSessionAsync(NpgsqlDataReader reader, CancellationToken ct)
        => new()
        {
            OrganizationId = new OrganizationId(reader.GetGuid(0)),
            Id = new DeviceSessionId(reader.GetGuid(1)),
            MemberId = new MemberId(reader.GetGuid(2)),
            DeviceId = reader.GetGuid(3),
            DeviceName = reader.GetString(4),
            TokenHash = await reader.GetFieldValueAsync<byte[]>(5, ct).ConfigureAwait(false),
            PrevTokenHash = await reader.IsDBNullAsync(6, ct).ConfigureAwait(false)
                ? null
                : await reader.GetFieldValueAsync<byte[]>(6, ct).ConfigureAwait(false),
            PrevValidUntil = await reader.IsDBNullAsync(7, ct).ConfigureAwait(false)
                ? null
                : await reader.GetFieldValueAsync<DateTimeOffset>(7, ct).ConfigureAwait(false),
            RetiredHash1 = await reader.IsDBNullAsync(8, ct).ConfigureAwait(false)
                ? null
                : await reader.GetFieldValueAsync<byte[]>(8, ct).ConfigureAwait(false),
            RetiredHash2 = await reader.IsDBNullAsync(9, ct).ConfigureAwait(false)
                ? null
                : await reader.GetFieldValueAsync<byte[]>(9, ct).ConfigureAwait(false),
            RetiredHash3 = await reader.IsDBNullAsync(10, ct).ConfigureAwait(false)
                ? null
                : await reader.GetFieldValueAsync<byte[]>(10, ct).ConfigureAwait(false),
            CreatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(11, ct).ConfigureAwait(false),
            LastSeenAt = await reader.GetFieldValueAsync<DateTimeOffset>(12, ct).ConfigureAwait(false),
            IdleExpiresAt = await reader.GetFieldValueAsync<DateTimeOffset>(13, ct).ConfigureAwait(false),
            AbsoluteExpiresAt = await reader.GetFieldValueAsync<DateTimeOffset>(14, ct).ConfigureAwait(false),
            RevokedAt = await reader.IsDBNullAsync(15, ct).ConfigureAwait(false)
                ? null
                : await reader.GetFieldValueAsync<DateTimeOffset>(15, ct).ConfigureAwait(false),
            RevokeReason = await reader.IsDBNullAsync(16, ct).ConfigureAwait(false)
                ? null
                : (SessionRevokeReason)reader.GetInt16(16),
            RevocationEpoch = reader.GetInt32(17),
        };

    private static string[] ToStringArray(IReadOnlyList<string> items)
    {
        if (items.Count == 0)
        {
            return [];
        }

        string[] result = new string[items.Count];
        for (int i = 0; i < items.Count; i++)
        {
            result[i] = items[i];
        }

        return result;
    }
}
