// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Identity;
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
            .OpenAsync(_dataSource, account.OrganizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            DateTimeOffset now = _timeProvider.GetUtcNow();

            using (NpgsqlCommand registry = new(OmnichannelSql.InsertRegistryRow, session.Connection, session.Transaction))
            {
                Add(registry, account.Id);
                Add(registry, account.OrganizationId.Value);
                Add(registry, (short)account.Kind);
                _ = await registry.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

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
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmnichannelSql.GetChannelAccount, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, channelAccountId);

            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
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
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmnichannelSql.FindChannelAccountByExternalUid, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, (short)kind);
            Add(cmd, externalAccountUid);

            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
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
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmnichannelSql.ListChannelAccounts, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);

            List<ChannelAccountRecord> rows = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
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
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmnichannelSql.SetChannelAccountState, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, channelAccountId);
            Add(cmd, (short)state);
            Add(cmd, reason);
            _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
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
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmnichannelSql.SaveSessionMaterial, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, channelAccountId);
            Add(cmd, encryptedMaterial);
            Add(cmd, externalAccountUid);
            Add(cmd, displayName);
            _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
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
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmnichannelSql.GetSessionMaterial, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, channelAccountId);

            object? scalar = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            return scalar as byte[];
        }
    }
    private static void Add(NpgsqlCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);
}
