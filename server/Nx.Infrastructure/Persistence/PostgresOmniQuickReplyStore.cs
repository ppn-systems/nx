// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Abstractions.Persistence;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.QuickReplies;

namespace Nx.Infrastructure.Persistence;

/// <summary>
/// PostgreSQL implementation of <see cref="IOmniQuickReplyStore"/>: hand-written AOT-safe Npgsql commands under
/// forced row-level security. Personal rows are filtered to their owner in SQL.
/// </summary>
public sealed class PostgresOmniQuickReplyStore : IOmniQuickReplyStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresOmniQuickReplyStore"/>.</summary>
    public PostgresOmniQuickReplyStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OmniQuickReplyTopicRecord>> ListTopicsAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmniQuickReplySql.ListTopics, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            return await ReadTopicsAsync(cmd, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OmniQuickReplyRecord>> ListVisibleAsync(OrganizationId organizationId, MemberId caller, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmniQuickReplySql.ListVisible, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, caller.Value);
            return await ReadQuickRepliesAsync(cmd, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<OmniQuickReplyRecord?> GetAsync(OrganizationId organizationId, Guid quickReplyId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            return await GetInternalAsync(session, organizationId, quickReplyId, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<OmniQuickReplyUpsertResult> UpsertAsync(
        OrganizationId organizationId,
        OmniQuickReplyRecord quickReply,
        MemberId by,
        int maxOrganization,
        int maxPersonal,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(quickReply);

        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            try
            {
                OmniQuickReplyRecord? stored;
                if (quickReply.Id == Guid.Empty || await GetInternalAsync(session, organizationId, quickReply.Id, ct).ConfigureAwait(false) is null)
                {
                    if (quickReply.Id != Guid.Empty)
                    {
                        return new OmniQuickReplyUpsertResult(OmniQuickReplyWriteStatus.NotFound, null);
                    }

                    bool personal = quickReply.Scope == QuickReplyScope.Personal;
                    long count = await CountScopeAsync(session, organizationId, quickReply.Scope, quickReply.OwnerMemberId, ct).ConfigureAwait(false);
                    if (count >= (personal ? maxPersonal : maxOrganization))
                    {
                        return new OmniQuickReplyUpsertResult(OmniQuickReplyWriteStatus.LimitReached, null);
                    }

                    using NpgsqlCommand insert = new(OmniQuickReplySql.InsertQuickReply, session.Connection, session.Transaction);
                    Add(insert, organizationId.Value);
                    Add(insert, Guid.CreateVersion7());
                    Add(insert, (short)quickReply.Scope);
                    AddNullable(insert, quickReply.OwnerMemberId, NpgsqlDbType.Uuid);
                    AddNullable(insert, quickReply.TopicId, NpgsqlDbType.Uuid);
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
                    using NpgsqlCommand update = new(OmniQuickReplySql.UpdateQuickReply, session.Connection, session.Transaction);
                    Add(update, organizationId.Value);
                    Add(update, quickReply.Id);
                    AddNullable(update, quickReply.TopicId, NpgsqlDbType.Uuid);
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

                await session.CommitAsync(ct).ConfigureAwait(false);
                return new OmniQuickReplyUpsertResult(OmniQuickReplyWriteStatus.Ok, stored);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                return new OmniQuickReplyUpsertResult(OmniQuickReplyWriteStatus.Conflict, null);
            }
        }
    }

    /// <inheritdoc />
    public async Task<bool> DeleteAsync(OrganizationId organizationId, Guid quickReplyId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmniQuickReplySql.DeleteQuickReply, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, quickReplyId);
            int deleted = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return deleted > 0;
        }
    }

    /// <inheritdoc />
    public async Task<OmniQuickReplyTopicRecord?> GetTopicAsync(OrganizationId organizationId, Guid topicId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmniQuickReplySql.GetTopic, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, topicId);
            IReadOnlyList<OmniQuickReplyTopicRecord> rows = await ReadTopicsAsync(cmd, ct).ConfigureAwait(false);
            return rows.Count == 0 ? null : rows[0];
        }
    }

    /// <inheritdoc />
    public async Task<OmniQuickReplyTopicRecord> UpsertTopicAsync(
        OrganizationId organizationId,
        OmniQuickReplyTopicRecord topic,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(topic);

        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmniQuickReplySql.UpsertTopic, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, topic.Id == Guid.Empty ? Guid.CreateVersion7() : topic.Id);
            Add(cmd, topic.Name);
            Add(cmd, (long)topic.ColorArgb);
            Add(cmd, topic.SortOrder);
            Add(cmd, now);
            OmniQuickReplyTopicRecord stored = (await ReadTopicsAsync(cmd, ct).ConfigureAwait(false))[0];
            await session.CommitAsync(ct).ConfigureAwait(false);
            return stored;
        }
    }

    /// <inheritdoc />
    public async Task<bool> DeleteTopicAsync(OrganizationId organizationId, Guid topicId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using (NpgsqlCommand clear = new(OmniQuickReplySql.ClearTopicOnQuickReplies, session.Connection, session.Transaction))
            {
                Add(clear, organizationId.Value);
                Add(clear, topicId);
                _ = await clear.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            using NpgsqlCommand delete = new(OmniQuickReplySql.DeleteTopic, session.Connection, session.Transaction);
            Add(delete, organizationId.Value);
            Add(delete, topicId);
            int deleted = await delete.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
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

    private static async Task<long> CountScopeAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        QuickReplyScope scope,
        Guid? owner,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(OmniQuickReplySql.CountScope, session.Connection, session.Transaction);
        Add(cmd, organizationId.Value);
        Add(cmd, (short)scope);
        AddNullable(cmd, scope == QuickReplyScope.Personal ? owner : null, NpgsqlDbType.Uuid);
        return (long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L);
    }

    private static async Task<OmniQuickReplyRecord?> GetInternalAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid quickReplyId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(OmniQuickReplySql.GetQuickReply, session.Connection, session.Transaction);
        Add(cmd, organizationId.Value);
        Add(cmd, quickReplyId);
        IReadOnlyList<OmniQuickReplyRecord> rows = await ReadQuickRepliesAsync(cmd, ct).ConfigureAwait(false);
        return rows.Count == 0 ? null : rows[0];
    }

    private static async Task<IReadOnlyList<OmniQuickReplyTopicRecord>> ReadTopicsAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        List<OmniQuickReplyTopicRecord> rows = [];
        using NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            rows.Add(new OmniQuickReplyTopicRecord
            {
                Id = reader.GetGuid(0),
                Name = reader.GetString(1),
                ColorArgb = (uint)reader.GetInt64(2),
                SortOrder = reader.GetInt32(3),
            });
        }

        return rows;
    }

    private static async Task<IReadOnlyList<OmniQuickReplyRecord>> ReadQuickRepliesAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        List<OmniQuickReplyRecord> rows = [];
        using NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            rows.Add(new OmniQuickReplyRecord
            {
                Id = reader.GetGuid(0),
                Scope = (QuickReplyScope)reader.GetInt16(1),
                OwnerMemberId = await reader.ReadNullableGuidAsync(2, ct).ConfigureAwait(false),
                TopicId = await reader.ReadNullableGuidAsync(3, ct).ConfigureAwait(false),
                Shortcut = reader.GetString(4),
                Title = reader.GetString(5),
                Body = reader.GetString(6),
                AttachmentObjectIds = await reader.GetFieldValueAsync<Guid[]>(7, ct).ConfigureAwait(false),
                SendImmediately = reader.GetBoolean(8),
                SortOrder = reader.GetInt32(9),
                UpdatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(10, ct).ConfigureAwait(false),
            });
        }

        return rows;
    }
}
