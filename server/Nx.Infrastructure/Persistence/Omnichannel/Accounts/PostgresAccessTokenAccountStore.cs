// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Infrastructure.Persistence.Identity.Audit;

namespace Nx.Infrastructure.Persistence.Omnichannel.Accounts;

/// <summary>
/// PostgreSQL implementation of <see cref="IAccessTokenAccountStore"/> under <c>FORCE ROW LEVEL SECURITY</c> via
/// <see cref="OrganizationDbSession"/>.
/// </summary>
public sealed class PostgresAccessTokenAccountStore : IAccessTokenAccountStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresAccessTokenAccountStore"/>.</summary>
    public PostgresAccessTokenAccountStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<AccessTokenAccountChange> ConnectAccessTokenAccountAsync(
        ChannelAccountRecord account,
        byte[] encryptedToken,
        MemberId actorMemberId,
        DateTimeOffset nowUtc,
        bool replacesExistingToken = false,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(encryptedToken);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, account.OrganizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            try
            {
                using (NpgsqlCommand registry = new(ChannelRegistrySql.InsertRegistryRow, session.Connection, session.Transaction))
                {
                    Add(registry, account.Id);
                    Add(registry, account.OrganizationId.Value);
                    Add(registry, (short)account.Kind);
                    _ = await registry.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                object? id;
                using (NpgsqlCommand upsert = new(AccessTokenAccountSql.UpsertAccessTokenAccount, session.Connection, session.Transaction))
                {
                    Add(upsert, account.OrganizationId.Value);
                    Add(upsert, account.Id);
                    Add(upsert, account.DisplayName);
                    Add(upsert, account.ExternalAccountUid);
                    Add(upsert, encryptedToken);
                    Add(upsert, account.CreatedByMemberId.Value);
                    Add(upsert, nowUtc);
                    Add(upsert, (short)account.Kind);
                    id = await upsert.ExecuteScalarAsync(ct).ConfigureAwait(false);
                }

                if (id is null)
                {
                    return AccessTokenAccountChange.NotFound;
                }
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                // The transaction is aborted; disposing the session rolls back the registry and account rows.
                return AccessTokenAccountChange.Conflict;
            }

            AuditAction action = replacesExistingToken ? AuditAction.ChannelAccountTokenUpdated : AuditAction.ChannelAccountConnected;
            await WriteAccountAuditAsync(session, account.OrganizationId, actorMemberId, action, account.Id, nowUtc, ct)
                .ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return AccessTokenAccountChange.Applied;
        }
    }

    /// <inheritdoc />
    public async Task<AccessTokenAccountChange> DisconnectAccessTokenAccountAsync(
        OrganizationId organizationId,
        ChannelKind kind,
        Guid channelAccountId,
        MemberId actorMemberId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            object? updated;
            using (NpgsqlCommand cmd = new(AccessTokenAccountSql.DisconnectAccessTokenAccount, session.Connection, session.Transaction))
            {
                Add(cmd, organizationId.Value);
                Add(cmd, channelAccountId);
                Add(cmd, nowUtc);
                Add(cmd, (short)kind);
                updated = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            }

            if (updated is null)
            {
                using NpgsqlCommand exists = new(AccessTokenAccountSql.ExistsAccessTokenAccount, session.Connection, session.Transaction);
                Add(exists, organizationId.Value);
                Add(exists, channelAccountId);
                Add(exists, (short)kind);
                object? row = await exists.ExecuteScalarAsync(ct).ConfigureAwait(false);
                return row is null ? AccessTokenAccountChange.NotFound : AccessTokenAccountChange.Unchanged;
            }

            await WriteAccountAuditAsync(session, organizationId, actorMemberId, AuditAction.ChannelAccountDisconnected, channelAccountId, nowUtc, ct)
                .ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return AccessTokenAccountChange.Applied;
        }
    }

    private static Task WriteAccountAuditAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        MemberId actorMemberId,
        AuditAction action,
        Guid channelAccountId,
        DateTimeOffset nowUtc,
        CancellationToken ct)
    {
        AuditLogEntry entry = AuditLogEntry.Create(
            organizationId,
            actorMemberId,
            action,
            nowUtc,
            detailJson: string.Concat("{\"channelAccountId\":\"", channelAccountId.ToString("D"), "\"}"),
            targetKind: AuditTargetKind.ChannelAccount,
            targetId: channelAccountId);
        return AuditLogWriter.InsertAuditLogAsync(session, organizationId, entry, ct);
    }

    private static void Add(NpgsqlCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);
}
