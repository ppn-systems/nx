// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Infrastructure.Persistence.Identity.Audit;

namespace Nx.Infrastructure.Persistence.Omnichannel.Accounts;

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
        return (await this.UpsertAsync(account, null, ct).ConfigureAwait(false))!;
    }

    /// <inheritdoc />
    public async Task<bool> TryCreateProxiedChannelAccountAsync(ChannelAccountRecord account, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(account);
        Guid proxyId = account.EgressProxyId ?? throw new ArgumentException("The account names no proxy.", nameof(account));
        return await this.UpsertAsync(account, proxyId, ct).ConfigureAwait(false) is not null;
    }

    // With a proxy id the assignment and its audit row commit together with the account, or nothing does.
    private async Task<ChannelAccountRecord?> UpsertAsync(ChannelAccountRecord account, Guid? proxyId, CancellationToken ct)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, account.OrganizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            DateTimeOffset now = _timeProvider.GetUtcNow();

            NpgsqlBatchCommand first = session.CreateFirstCommand(ChannelRegistrySql.InsertRegistryRow);
            Add(first, account.Id);
            Add(first, account.OrganizationId.Value);
            Add(first, (short)account.Kind);
            _ = await session.ExecuteFirstNonQueryAsync(ct).ConfigureAwait(false);

            ChannelAccountRecord saved;
            using (NpgsqlCommand cmd = new(ChannelAccountSql.UpsertChannelAccount, session.Connection, session.Transaction))
            {
                Add(cmd, account.OrganizationId.Value);
                Add(cmd, account.Id);
                Add(cmd, (short)account.Kind);
                Add(cmd, account.DisplayName);
                Add(cmd, account.ExternalAccountUid);
                Add(cmd, (short)account.State);
                Add(cmd, account.StateReason);
                Add(cmd, account.CreatedByMemberId.Value);
                Add(cmd, now);

                NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    _ = await reader.ReadAsync(ct).ConfigureAwait(false);
                    saved = await OmnichannelDataReaderMapper.ReadAccountAsync(reader, ct).ConfigureAwait(false);
                }
            }

            if (proxyId is { } assigned)
            {
                try
                {
                    using NpgsqlCommand assign = new(EgressProxySql.SetChannelAccountProxy, session.Connection, session.Transaction);
                    Add(assign, account.OrganizationId.Value);
                    Add(assign, account.Id);
                    Add(assign, assigned);
                    _ = await assign.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
                catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ForeignKeyViolation)
                {
                    return null;
                }

                AuditLogEntry entry = AuditLogEntry.Create(
                    account.OrganizationId,
                    account.CreatedByMemberId,
                    AuditAction.ChannelAccountProxyChanged,
                    now,
                    detailJson: string.Concat("{\"channelAccountId\":\"", account.Id.ToString("D"), "\",\"proxyId\":\"", assigned.ToString("D"), "\",\"removed\":false}"),
                    targetKind: AuditTargetKind.ChannelAccount,
                    targetId: account.Id);
                await AuditLogWriter.InsertAuditLogAsync(session, account.OrganizationId, entry, ct).ConfigureAwait(false);
                saved = saved with { EgressProxyId = assigned };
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
            NpgsqlBatchCommand first = session.CreateFirstCommand(ChannelAccountSql.GetChannelAccount);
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
            NpgsqlBatchCommand first = session.CreateFirstCommand(ChannelAccountSql.FindChannelAccountByExternalUid);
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
            NpgsqlBatchCommand first = session.CreateFirstCommand(ChannelAccountSql.ListChannelAccounts);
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
            NpgsqlBatchCommand first = session.CreateFirstCommand(ChannelAccountSql.SetChannelAccountState);
            Add(first, organizationId.Value);
            Add(first, channelAccountId);
            Add(first, (short)state);
            Add(first, reason);
            _ = await session.ExecuteFirstNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<bool> TryExpireChannelAccountAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        DateTimeOffset? lastConnectedAt,
        string reason,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(reason);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(ChannelAccountSql.TryExpireChannelAccount);
            Add(first, organizationId.Value);
            Add(first, channelAccountId);
            Add(first, (short)ChannelAccountState.NeedsRelogin);
            Add(first, reason);
            Add(first, lastConnectedAt?.ToUniversalTime());
            int rows = await session.ExecuteFirstNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return rows > 0;
        }
    }

    /// <inheritdoc />
    public async Task MarkChannelAccountsServedAsync(
        OrganizationId organizationId,
        IReadOnlyList<Guid> channelAccountIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(channelAccountIds);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(ChannelAccountSql.MarkChannelAccountsServed);
            Add(first, organizationId.Value);
            Add(first, channelAccountIds.ToArray());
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
            NpgsqlBatchCommand first = session.CreateFirstCommand(ChannelAccountSql.SaveSessionMaterial);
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
            using (NpgsqlCommand lockCmd = new(ChannelAccountSql.LockChannelAccountManager, session.Connection, session.Transaction))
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
                using NpgsqlCommand update = new(ChannelAccountSql.SetChannelAccountManager, session.Connection, session.Transaction);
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
            NpgsqlBatchCommand first = session.CreateFirstCommand(ChannelAccountSql.GetSessionMaterial);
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
