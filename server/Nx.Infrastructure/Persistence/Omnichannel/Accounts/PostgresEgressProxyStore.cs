// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Omnichannel.Proxies;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Infrastructure.Persistence.Identity.Audit;

namespace Nx.Infrastructure.Persistence.Omnichannel.Accounts;

/// <summary>PostgreSQL implementation of <see cref="IEgressProxyStore"/>. Audit rows carry ids only.</summary>
public sealed class PostgresEgressProxyStore : IEgressProxyStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresEgressProxyStore"/>.</summary>
    public PostgresEgressProxyStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<EgressProxyUsage>> ListEgressProxiesAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await this.OpenAsync(organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = Command(session, EgressProxySql.ListEgressProxies, organizationId.Value);
            List<EgressProxyUsage> rows = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    EgressProxyRecord proxy = await ReadAsync(reader, ct).ConfigureAwait(false);
                    rows.Add(new EgressProxyUsage(proxy, reader.GetInt32(10)));
                }
            }

            return rows;
        }
    }

    /// <inheritdoc />
    public async Task<EgressProxyRecord?> GetEgressProxyAsync(OrganizationId organizationId, Guid proxyId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await this.OpenAsync(organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = Command(session, EgressProxySql.GetEgressProxy, organizationId.Value, proxyId);
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                return await reader.ReadAsync(ct).ConfigureAwait(false) ? await ReadAsync(reader, ct).ConfigureAwait(false) : null;
            }
        }
    }

    /// <inheritdoc />
    public async Task<EgressProxyChange> CreateEgressProxyAsync(EgressProxyRecord proxy, MemberId actorMemberId, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(proxy);
        Guid organization = proxy.OrganizationId.Value;
        OrganizationDbSession session = await this.OpenAsync(proxy.OrganizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using (NpgsqlCommand guard = Command(session, EgressProxySql.LockEgressProxyCreation, organization))
            {
                _ = await guard.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            using (NpgsqlCommand count = Command(session, EgressProxySql.CountEgressProxies, organization))
            {
                if (await count.ExecuteScalarAsync(ct).ConfigureAwait(false) is int held && held >= EgressProxyRules.MaxPerOrganization)
                {
                    return EgressProxyChange.LimitReached;
                }
            }

            using (NpgsqlCommand insert = Command(
                session,
                EgressProxySql.InsertEgressProxy,
                organization,
                proxy.Id,
                proxy.Name,
                (short)proxy.Kind,
                proxy.Host,
                proxy.Port,
                proxy.EncryptedCredentials,
                proxy.Revision,
                nowUtc))
            {
                _ = await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await AuditProxyAsync(session, proxy.OrganizationId, actorMemberId, AuditAction.EgressProxyCreated, proxy.Id, nowUtc, ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return EgressProxyChange.Applied;
        }
    }

    /// <inheritdoc />
    public async Task<EgressProxyChange> UpdateEgressProxyAsync(
        EgressProxyRecord proxy,
        int expectedRevision,
        MemberId actorMemberId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(proxy);
        OrganizationDbSession session = await this.OpenAsync(proxy.OrganizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using (NpgsqlCommand update = Command(
                session,
                EgressProxySql.UpdateEgressProxy,
                proxy.OrganizationId.Value,
                proxy.Id,
                proxy.Name,
                (short)proxy.Kind,
                proxy.Host,
                proxy.Port,
                proxy.EncryptedCredentials,
                proxy.Revision,
                nowUtc,
                expectedRevision))
            {
                if (await update.ExecuteNonQueryAsync(ct).ConfigureAwait(false) == 0)
                {
                    return EgressProxyChange.Conflict;
                }
            }

            await AuditProxyAsync(session, proxy.OrganizationId, actorMemberId, AuditAction.EgressProxyChanged, proxy.Id, nowUtc, ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return EgressProxyChange.Applied;
        }
    }

    /// <inheritdoc />
    public async Task<EgressProxyChange> DeleteEgressProxyAsync(
        OrganizationId organizationId,
        Guid proxyId,
        MemberId actorMemberId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await this.OpenAsync(organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            // The row lock keeps an assignment from appearing between the use check and the delete.
            if (await LockProxyAsync(session, organizationId, proxyId, ct).ConfigureAwait(false) is null)
            {
                return EgressProxyChange.NotFound;
            }

            using (NpgsqlCommand used = Command(session, EgressProxySql.IsEgressProxyUsed, organizationId.Value, proxyId))
            {
                if (await used.ExecuteScalarAsync(ct).ConfigureAwait(false) is true)
                {
                    return EgressProxyChange.Conflict;
                }
            }

            using (NpgsqlCommand delete = Command(session, EgressProxySql.DeleteEgressProxy, organizationId.Value, proxyId))
            {
                _ = await delete.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await AuditProxyAsync(session, organizationId, actorMemberId, AuditAction.EgressProxyDeleted, proxyId, nowUtc, ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return EgressProxyChange.Applied;
        }
    }

    /// <inheritdoc />
    public async Task<EgressProxyChange> SetChannelAccountProxyAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        Guid? proxyId,
        MemberId actorMemberId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await this.OpenAsync(organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            Guid? previous;
            using (NpgsqlCommand lockAccount = Command(session, EgressProxySql.LockChannelAccountProxy, organizationId.Value, channelAccountId))
            {
                NpgsqlDataReader reader = await lockAccount.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        return EgressProxyChange.NotFound;
                    }

                    previous = await reader.ReadNullableGuidAsync(0, ct).ConfigureAwait(false);
                }
            }

            if (previous == proxyId)
            {
                return EgressProxyChange.Unchanged;
            }

            try
            {
                using NpgsqlCommand update = Command(session, EgressProxySql.SetChannelAccountProxy, organizationId.Value, channelAccountId, proxyId);
                _ = await update.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ForeignKeyViolation)
            {
                return EgressProxyChange.NotFound;
            }

            string detail = string.Concat(
                "{\"channelAccountId\":\"",
                channelAccountId.ToString("D"),
                "\",\"proxyId\":\"",
                (proxyId ?? previous!.Value).ToString("D"),
                proxyId is null ? "\",\"removed\":true}" : "\",\"removed\":false}");
            AuditLogEntry entry = AuditLogEntry.Create(
                organizationId,
                actorMemberId,
                AuditAction.ChannelAccountProxyChanged,
                nowUtc,
                detailJson: detail,
                targetKind: AuditTargetKind.ChannelAccount,
                targetId: channelAccountId);
            await AuditLogWriter.InsertAuditLogAsync(session, organizationId, entry, ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return EgressProxyChange.Applied;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<Guid, EgressProxyBinding>> ListProxyBindingsAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await this.OpenAsync(organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = Command(session, EgressProxySql.ListProxyBindings, organizationId.Value);
            Dictionary<Guid, EgressProxyBinding> bindings = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    Guid? proxyId = await reader.ReadNullableGuidAsync(1, ct).ConfigureAwait(false);
                    bindings[reader.GetGuid(0)] = new EgressProxyBinding(proxyId, reader.GetInt32(2));
                }
            }

            return bindings;
        }
    }

    /// <inheritdoc />
    public async Task<EgressProxyChange> TryCreateProxyCheckAsync(ConnectorCommandRecord command, Guid proxyId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        OrganizationDbSession session = await this.OpenAsync(command.OrganizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            // The row lock makes two requests for one proxy take turns: the second sees the first one's command.
            if (await LockProxyAsync(session, command.OrganizationId, proxyId, ct).ConfigureAwait(false) is null)
            {
                return EgressProxyChange.NotFound;
            }

            using (NpgsqlCommand live = Command(session, EgressProxySql.IsProxyCheckLive, command.OrganizationId.Value, proxyId))
            {
                if (await live.ExecuteScalarAsync(ct).ConfigureAwait(false) is true)
                {
                    return EgressProxyChange.Conflict;
                }
            }

            using (NpgsqlCommand insert = Command(
                session,
                ConnectorCommandSql.InsertConnectorCommand,
                command.OrganizationId.Value,
                command.Id,
                (short)command.ChannelKind,
                command.ChannelAccountId,
                (short)command.Kind,
                (short)command.State,
                command.RequestedByMemberId.Value,
                command.PayloadJson,
                command.CreatedAt.ToUniversalTime(),
                command.ExpiresAt.ToUniversalTime()))
            {
                _ = await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return EgressProxyChange.Applied;
        }
    }

    /// <inheritdoc />
    public async Task SaveProxyCheckAsync(
        OrganizationId organizationId,
        Guid proxyId,
        int revision,
        EgressProxyCheckOutcome outcome,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await this.OpenAsync(organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using (NpgsqlCommand save = Command(session, EgressProxySql.SaveProxyCheck, organizationId.Value, proxyId, revision, nowUtc, (short)outcome))
            {
                _ = await save.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    private Task<OrganizationDbSession> OpenAsync(OrganizationId organizationId, CancellationToken ct)
        => OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct);

    private static NpgsqlCommand Command(OrganizationDbSession session, string sql, params object?[] values)
    {
        NpgsqlCommand command = new(sql, session.Connection, session.Transaction);
        foreach (object? value in values)
        {
            _ = command.Parameters.AddWithValue(value ?? DBNull.Value);
        }

        return command;
    }

    private static async Task<int?> LockProxyAsync(OrganizationDbSession session, OrganizationId organizationId, Guid proxyId, CancellationToken ct)
    {
        using NpgsqlCommand cmd = Command(session, EgressProxySql.LockEgressProxy, organizationId.Value, proxyId);
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is int revision ? revision : null;
    }

    private static Task AuditProxyAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        MemberId actorMemberId,
        AuditAction action,
        Guid proxyId,
        DateTimeOffset nowUtc,
        CancellationToken ct)
    {
        AuditLogEntry entry = AuditLogEntry.Create(
            organizationId,
            actorMemberId,
            action,
            nowUtc,
            detailJson: string.Concat("{\"proxyId\":\"", proxyId.ToString("D"), "\"}"),
            targetKind: AuditTargetKind.EgressProxy,
            targetId: proxyId);
        return AuditLogWriter.InsertAuditLogAsync(session, organizationId, entry, ct);
    }

    private static async Task<EgressProxyRecord> ReadAsync(NpgsqlDataReader reader, CancellationToken ct)
        => new()
        {
            OrganizationId = new OrganizationId(reader.GetGuid(0)),
            Id = reader.GetGuid(1),
            Name = reader.GetString(2),
            Kind = (EgressProxyKind)(byte)reader.GetInt16(3),
            Host = reader.GetString(4),
            Port = reader.GetInt32(5),
            EncryptedCredentials = await reader.IsDBNullAsync(6, ct).ConfigureAwait(false)
                ? null
                : await reader.GetFieldValueAsync<byte[]>(6, ct).ConfigureAwait(false),
            Revision = reader.GetInt32(7),
            CheckedAt = await reader.ReadNullableDateTimeOffsetAsync(8, ct).ConfigureAwait(false),
            CheckOutcome = (EgressProxyCheckOutcome)(byte)reader.GetInt16(9),
        };
}
