// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel.QuickReplies;
using Nx.Infrastructure.Persistence.Identity;

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>
/// PostgreSQL implementation of <see cref="IQuickReplyStore"/>: hand-written AOT-safe Npgsql commands under
/// forced row-level security. Personal rows are filtered to their owner in SQL.
/// </summary>
public sealed class PostgresQuickReplyStore : IQuickReplyStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresQuickReplyStore"/>.</summary>
    public PostgresQuickReplyStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<QuickReplyRecord>> ListVisibleAsync(OrganizationId organizationId, MemberId caller, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(QuickReplySql.ListVisible, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, caller.Value);
            return await ReadQuickRepliesAsync(cmd, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<QuickReplyRecord?> GetAsync(OrganizationId organizationId, Guid quickReplyId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            return await GetInternalAsync(session, organizationId, quickReplyId, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<QuickReplyUpsertResult> UpsertAsync(
        OrganizationId organizationId,
        QuickReplyRecord quickReply,
        MemberId by,
        int maxOrganization,
        int maxPersonal,
        DateTimeOffset now,
        AuditLogEntry? audit = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(quickReply);

        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            try
            {
                QuickReplyRecord? stored;
                bool changed = true;
                QuickReplyRecord? current = quickReply.Id == Guid.Empty
                    ? null
                    : await GetInternalAsync(session, organizationId, quickReply.Id, ct).ConfigureAwait(false);
                if (current is null)
                {
                    if (quickReply.Id != Guid.Empty)
                    {
                        return new QuickReplyUpsertResult(QuickReplyWriteStatus.NotFound, null);
                    }

                    bool personal = quickReply.Scope == QuickReplyScope.Personal;
                    long count = await CountScopeAsync(session, organizationId, quickReply.Scope, quickReply.OwnerMemberId, ct).ConfigureAwait(false);
                    if (count >= (personal ? maxPersonal : maxOrganization))
                    {
                        return new QuickReplyUpsertResult(QuickReplyWriteStatus.LimitReached, null);
                    }

                    using NpgsqlCommand insert = new(QuickReplySql.InsertQuickReply, session.Connection, session.Transaction);
                    Add(insert, organizationId.Value);
                    Add(insert, Guid.CreateVersion7());
                    Add(insert, (short)quickReply.Scope);
                    AddNullable(insert, quickReply.OwnerMemberId, NpgsqlDbType.Uuid);
                    Add(insert, quickReply.Shortcut);
                    Add(insert, quickReply.Title);
                    Add(insert, quickReply.Body);
                    Add(insert, ToArray(quickReply.AttachmentObjectIds));
                    Add(insert, quickReply.SendImmediately);
                    Add(insert, quickReply.SortOrder);
                    Add(insert, now);
                    Add(insert, by.Value);
                    stored = (await ReadQuickRepliesAsync(insert, ct).ConfigureAwait(false))[0];
                }
                else
                {
                    changed = !HasSameContent(current, quickReply);
                    using NpgsqlCommand update = new(QuickReplySql.UpdateQuickReply, session.Connection, session.Transaction);
                    Add(update, organizationId.Value);
                    Add(update, quickReply.Id);
                    Add(update, quickReply.Shortcut);
                    Add(update, quickReply.Title);
                    Add(update, quickReply.Body);
                    Add(update, ToArray(quickReply.AttachmentObjectIds));
                    Add(update, quickReply.SendImmediately);
                    Add(update, quickReply.SortOrder);
                    Add(update, now);
                    Add(update, by.Value);
                    stored = (await ReadQuickRepliesAsync(update, ct).ConfigureAwait(false))[0];
                }

                if (changed && audit is not null)
                {
                    await AuditLogWriter.InsertAuditLogAsync(session, organizationId, audit with { TargetId = stored.Id }, ct).ConfigureAwait(false);
                }

                await session.CommitAsync(ct).ConfigureAwait(false);
                return new QuickReplyUpsertResult(QuickReplyWriteStatus.Ok, stored);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                return new QuickReplyUpsertResult(QuickReplyWriteStatus.Conflict, null);
            }
        }
    }

    /// <inheritdoc />
    public async Task<bool> DeleteAsync(OrganizationId organizationId, Guid quickReplyId, AuditLogEntry? audit = null, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(QuickReplySql.DeleteQuickReply, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, quickReplyId);
            int deleted = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            if (deleted > 0 && audit is not null)
            {
                await AuditLogWriter.InsertAuditLogAsync(session, organizationId, audit with { TargetId = quickReplyId }, ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return deleted > 0;
        }
    }

    private static void Add(NpgsqlCommand cmd, object value)
        => _ = cmd.Parameters.AddWithValue(value);

    private static void AddNullable(NpgsqlCommand cmd, Guid? value, NpgsqlDbType type)
        => _ = cmd.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = type, Value = value.HasValue ? value.Value : DBNull.Value });

    private static Guid[] ToArray(IReadOnlyList<Guid> ids)
    {
        Guid[] result = new Guid[ids.Count];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = ids[i];
        }

        return result;
    }

    private static bool HasSameContent(QuickReplyRecord current, QuickReplyRecord next)
        => string.Equals(current.Shortcut, next.Shortcut, StringComparison.Ordinal)
            && string.Equals(current.Title, next.Title, StringComparison.Ordinal)
            && string.Equals(current.Body, next.Body, StringComparison.Ordinal)
            && current.AttachmentObjectIds.SequenceEqual(next.AttachmentObjectIds)
            && current.SendImmediately == next.SendImmediately
            && current.SortOrder == next.SortOrder;

    private static async Task<long> CountScopeAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        QuickReplyScope scope,
        Guid? owner,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(QuickReplySql.CountScope, session.Connection, session.Transaction);
        Add(cmd, organizationId.Value);
        Add(cmd, (short)scope);
        AddNullable(cmd, scope == QuickReplyScope.Personal ? owner : null, NpgsqlDbType.Uuid);
        return (long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L);
    }

    private static async Task<QuickReplyRecord?> GetInternalAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid quickReplyId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(QuickReplySql.GetQuickReply, session.Connection, session.Transaction);
        Add(cmd, organizationId.Value);
        Add(cmd, quickReplyId);
        IReadOnlyList<QuickReplyRecord> rows = await ReadQuickRepliesAsync(cmd, ct).ConfigureAwait(false);
        return rows.Count == 0 ? null : rows[0];
    }

    private static async Task<IReadOnlyList<QuickReplyRecord>> ReadQuickRepliesAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        List<QuickReplyRecord> rows = [];
        using NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            rows.Add(new QuickReplyRecord
            {
                Id = reader.GetGuid(0),
                Scope = (QuickReplyScope)reader.GetInt16(1),
                OwnerMemberId = await reader.ReadNullableGuidAsync(2, ct).ConfigureAwait(false),
                Shortcut = reader.GetString(3),
                Title = reader.GetString(4),
                Body = reader.GetString(5),
                AttachmentObjectIds = await reader.GetFieldValueAsync<Guid[]>(6, ct).ConfigureAwait(false),
                SendImmediately = reader.GetBoolean(7),
                SortOrder = reader.GetInt32(8),
                UpdatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(9, ct).ConfigureAwait(false),
            });
        }

        return rows;
    }
}
