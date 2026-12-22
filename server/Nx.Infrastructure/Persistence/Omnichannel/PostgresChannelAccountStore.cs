// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Infrastructure.Persistence.Identity;

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>
/// PostgreSQL implementation of <see cref="IChannelAccountStore"/> for channel accounts and their session material, using hand-written AOT-safe Npgsql commands
/// and transaction-scoped <c>FORCE ROW LEVEL SECURITY</c> via <see cref="OrganizationDbSession"/>.
/// </summary>
public sealed class PostgresChannelAccountStore : IChannelAccountStore
{
    private readonly NpgsqlDataSource _dataSource;
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a new <see cref="PostgresChannelAccountStore"/>.</summary>
    public PostgresChannelAccountStore(NpgsqlDataSource dataSource, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<ChannelAccountRecord> UpsertChannelAccountAsync(
        ChannelAccountRecord account,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(account);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, account.OrganizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            DateTimeOffset now = _timeProvider.GetUtcNow();

            NpgsqlBatchCommand first = session.CreateFirstCommand(OmnichannelSql.InsertRegistryRow);
            Add(first, account.Id);
            Add(first, account.OrganizationId.Value);
            Add(first, (short)account.Kind);
            _ = await session.ExecuteFirstNonQueryAsync(ct).ConfigureAwait(false);

            ChannelAccountRecord saved;
            using (NpgsqlCommand cmd = new(OmnichannelSql.UpsertChannelAccount, session.Connection, session.Transaction))
            {
                Add(cmd, account.OrganizationId.Value);
                Add(cmd, account.Id);
                Add(cmd, (short)account.Kind);
                Add(cmd, account.DisplayName);
                Add(cmd, account.ExternalAccountUid);
                Add(cmd, (short)account.State);
                Add(cmd, account.StateReason);
                Add(cmd, account.ProxyUrl);
                Add(cmd, account.CreatedByMemberId.Value);
                Add(cmd, now);

                NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    _ = await reader.ReadAsync(ct).ConfigureAwait(false);
                    saved = await OmnichannelDataReaderMapper.ReadAccountAsync(reader, ct).ConfigureAwait(false);
                }
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return saved;
        }
    }

    /// <inheritdoc />
    public async Task<ChannelAccountRecord?> GetChannelAccountAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(OmnichannelSql.GetChannelAccount);
            Add(first, organizationId.Value);
            Add(first, channelAccountId);

            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                return await reader.ReadAsync(ct).ConfigureAwait(false)
                    ? await OmnichannelDataReaderMapper.ReadAccountAsync(reader, ct).ConfigureAwait(false)
                    : null;
            }
        }
    }

    /// <inheritdoc />
    public async Task<ChannelAccountRecord?> FindChannelAccountByExternalUidAsync(
        OrganizationId organizationId,
        ChannelKind kind,
        string externalAccountUid,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(OmnichannelSql.FindChannelAccountByExternalUid);
            Add(first, organizationId.Value);
            Add(first, (short)kind);
            Add(first, externalAccountUid);

            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                return await reader.ReadAsync(ct).ConfigureAwait(false)
                    ? await OmnichannelDataReaderMapper.ReadAccountAsync(reader, ct).ConfigureAwait(false)
                    : null;
            }
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ChannelAccountRecord>> ListChannelAccountsAsync(
        OrganizationId organizationId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(OmnichannelSql.ListChannelAccounts);
            Add(first, organizationId.Value);

            List<ChannelAccountRecord> rows = [];
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    rows.Add(await OmnichannelDataReaderMapper.ReadAccountAsync(reader, ct).ConfigureAwait(false));
                }
            }

            return rows;
        }
    }

    /// <inheritdoc />
    public async Task SetChannelAccountStateAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        ChannelAccountState state,
        string reason,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(reason);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(OmnichannelSql.SetChannelAccountState);
            Add(first, organizationId.Value);
            Add(first, channelAccountId);
            Add(first, (short)state);
            Add(first, reason);
            _ = await session.ExecuteFirstNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task SaveSessionMaterialAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        byte[] encryptedMaterial,
        string externalAccountUid,
        string displayName,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(encryptedMaterial);
        ArgumentException.ThrowIfNullOrWhiteSpace(externalAccountUid);
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(OmnichannelSql.SaveSessionMaterial);
            Add(first, organizationId.Value);
            Add(first, channelAccountId);
            Add(first, encryptedMaterial);
            Add(first, externalAccountUid);
            Add(first, displayName);
            _ = await session.ExecuteFirstNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<ChannelAccountManagerChange> SetChannelAccountManagerAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        MemberId? managerMemberId,
        MemberId actorMemberId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            Guid? previous;
            using (NpgsqlCommand lockCmd = new(OmnichannelSql.LockChannelAccountManager, session.Connection, session.Transaction))
            {
                Add(lockCmd, organizationId.Value);
                Add(lockCmd, channelAccountId);

                NpgsqlDataReader reader = await lockCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        return ChannelAccountManagerChange.NotFound;
                    }

                    previous = await reader.ReadNullableGuidAsync(0, ct).ConfigureAwait(false);
                }
            }

            Guid? requested = managerMemberId?.Value;
            if (previous == requested)
            {
                return ChannelAccountManagerChange.Unchanged;
            }

            try
            {
                using NpgsqlCommand update = new(OmnichannelSql.SetChannelAccountManager, session.Connection, session.Transaction);
                Add(update, organizationId.Value);
                Add(update, channelAccountId);
                Add(update, requested);
                _ = await update.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ForeignKeyViolation)
            {
                return ChannelAccountManagerChange.NotFound;
            }

            MemberId? target = managerMemberId ?? (previous is { } prior ? new MemberId(prior) : null);
            AuditLogEntry entry = AuditLogEntry.Create(
                organizationId,
                actorMemberId,
                managerMemberId is null ? AuditAction.ChannelAccountManagerCleared : AuditAction.ChannelAccountManagerSet,
                nowUtc,
                targetMemberId: target,
                detailJson: string.Concat("{\"channelAccountId\":\"", channelAccountId.ToString("D"), "\"}"),
                targetKind: AuditTargetKind.ChannelAccount,
                targetId: channelAccountId);
            await AuditLogWriter.InsertAuditLogAsync(session, organizationId, entry, ct).ConfigureAwait(false);

            await session.CommitAsync(ct).ConfigureAwait(false);
            return ChannelAccountManagerChange.Applied;
        }
    }

    /// <inheritdoc />
    public async Task<byte[]?> GetSessionMaterialAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(OmnichannelSql.GetSessionMaterial);
            Add(first, organizationId.Value);
            Add(first, channelAccountId);

            object? scalar = await session.ExecuteFirstScalarAsync(ct).ConfigureAwait(false);
            return scalar as byte[];
        }
    }
    private static void Add(NpgsqlCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);

    private static void Add(NpgsqlBatchCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);
}

/// <summary>
/// PostgreSQL implementation of <see cref="IFacebookPageAccountStore"/>: Facebook Page connect and disconnect with the encrypted
/// Page token, registry row and audit written in one tenant transaction.
/// </summary>
public sealed class PostgresFacebookPageAccountStore : IFacebookPageAccountStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresFacebookPageAccountStore"/>.</summary>
    public PostgresFacebookPageAccountStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<FacebookPageChange> ConnectFacebookPageAsync(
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
                using (NpgsqlCommand registry = new(OmnichannelSql.InsertRegistryRow, session.Connection, session.Transaction))
                {
                    Add(registry, account.Id);
                    Add(registry, account.OrganizationId.Value);
                    Add(registry, (short)ChannelKind.FacebookPage);
                    _ = await registry.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                object? id;
                using (NpgsqlCommand upsert = new(FacebookPageAccountSql.UpsertFacebookPageAccount, session.Connection, session.Transaction))
                {
                    Add(upsert, account.OrganizationId.Value);
                    Add(upsert, account.Id);
                    Add(upsert, account.DisplayName);
                    Add(upsert, account.ExternalAccountUid);
                    Add(upsert, encryptedToken);
                    Add(upsert, account.CreatedByMemberId.Value);
                    Add(upsert, nowUtc);
                    id = await upsert.ExecuteScalarAsync(ct).ConfigureAwait(false);
                }

                if (id is null)
                {
                    return FacebookPageChange.NotFound;
                }
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                // The transaction is aborted; disposing the session rolls back the registry and account rows.
                return FacebookPageChange.Conflict;
            }

            AuditAction action = replacesExistingToken ? AuditAction.ChannelAccountTokenUpdated : AuditAction.ChannelAccountConnected;
            await WriteAccountAuditAsync(session, account.OrganizationId, actorMemberId, action, account.Id, nowUtc, ct)
                .ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return FacebookPageChange.Applied;
        }
    }

    /// <inheritdoc />
    public async Task<FacebookPageChange> DisconnectFacebookPageAsync(
        OrganizationId organizationId,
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
            using (NpgsqlCommand cmd = new(FacebookPageAccountSql.DisconnectFacebookPageAccount, session.Connection, session.Transaction))
            {
                Add(cmd, organizationId.Value);
                Add(cmd, channelAccountId);
                Add(cmd, nowUtc);
                updated = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            }

            if (updated is null)
            {
                using NpgsqlCommand exists = new(FacebookPageAccountSql.ExistsFacebookPageAccount, session.Connection, session.Transaction);
                Add(exists, organizationId.Value);
                Add(exists, channelAccountId);
                object? row = await exists.ExecuteScalarAsync(ct).ConfigureAwait(false);
                return row is null ? FacebookPageChange.NotFound : FacebookPageChange.Unchanged;
            }

            await WriteAccountAuditAsync(session, organizationId, actorMemberId, AuditAction.ChannelAccountDisconnected, channelAccountId, nowUtc, ct)
                .ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return FacebookPageChange.Applied;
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
