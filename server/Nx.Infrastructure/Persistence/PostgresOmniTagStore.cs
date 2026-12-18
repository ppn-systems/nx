// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Tags;

namespace Nx.Infrastructure.Persistence;

/// <summary>
/// PostgreSQL implementation of <see cref="IOmniTagStore"/>: hand-written AOT-safe Npgsql commands under forced
/// row-level security. Tags are a catalog plus a join table; archived tags stay attached to conversations.
/// </summary>
public sealed class PostgresOmniTagStore : IOmniTagStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresOmniTagStore"/>.</summary>
    public PostgresOmniTagStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OmniTagRecord>> ListAsync(OrganizationId organizationId, bool includeArchived, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(includeArchived ? OmniTagSql.ListAll : OmniTagSql.ListActive, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            return await ReadTagsAsync(cmd, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<OmniTagUpsertResult> UpsertAsync(
        OrganizationId organizationId,
        Guid tagId,
        string name,
        uint colorArgb,
        MemberId by,
        int maxActive,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(name);

        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            try
            {
                OmniTagRecord? stored;
                if (tagId == Guid.Empty)
                {
                    if (await CountActiveAsync(session, organizationId, ct).ConfigureAwait(false) >= maxActive)
                    {
                        return new OmniTagUpsertResult(OmniTagWriteStatus.LimitReached, null);
                    }

                    using NpgsqlCommand insert = new(OmniTagSql.InsertTag, session.Connection, session.Transaction);
                    Add(insert, organizationId.Value);
                    Add(insert, Guid.CreateVersion7());
                    Add(insert, name);
                    Add(insert, (long)colorArgb);
                    Add(insert, now);
                    Add(insert, by.Value);
                    stored = (await ReadTagsAsync(insert, ct).ConfigureAwait(false))[0];
                }
                else
                {
                    if (await GetLockedAsync(session, organizationId, tagId, ct).ConfigureAwait(false) is null)
                    {
                        return new OmniTagUpsertResult(OmniTagWriteStatus.NotFound, null);
                    }

                    using NpgsqlCommand update = new(OmniTagSql.UpdateTag, session.Connection, session.Transaction);
                    Add(update, organizationId.Value);
                    Add(update, tagId);
                    Add(update, name);
                    Add(update, (long)colorArgb);
                    Add(update, now);
                    stored = (await ReadTagsAsync(update, ct).ConfigureAwait(false))[0];
                }

                await session.CommitAsync(ct).ConfigureAwait(false);
                return new OmniTagUpsertResult(OmniTagWriteStatus.Ok, stored);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                return new OmniTagUpsertResult(OmniTagWriteStatus.Conflict, null);
            }
        }
    }

    /// <inheritdoc />
    public async Task<OmniTagWriteStatus> SetArchivedAsync(
        OrganizationId organizationId,
        Guid tagId,
        bool archived,
        int maxActive,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            try
            {
                OmniTagRecord? current = await GetLockedAsync(session, organizationId, tagId, ct).ConfigureAwait(false);
                if (current is null)
                {
                    return OmniTagWriteStatus.NotFound;
                }

                if (current.Archived == archived)
                {
                    return OmniTagWriteStatus.Ok;
                }

                if (!archived && await CountActiveAsync(session, organizationId, ct).ConfigureAwait(false) >= maxActive)
                {
                    return OmniTagWriteStatus.LimitReached;
                }

                using NpgsqlCommand cmd = new(OmniTagSql.SetArchived, session.Connection, session.Transaction);
                Add(cmd, organizationId.Value);
                Add(cmd, tagId);
                Add(cmd, archived);
                Add(cmd, now);
                _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                await session.CommitAsync(ct).ConfigureAwait(false);
                return OmniTagWriteStatus.Ok;
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                return OmniTagWriteStatus.Conflict;
            }
        }
    }

    /// <inheritdoc />
    public async Task<bool> ReorderAsync(OrganizationId organizationId, IReadOnlyList<Guid> orderedTagIds, DateTimeOffset now, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(orderedTagIds);

        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            Guid[] ids = [.. orderedTagIds];
            using NpgsqlCommand cmd = new(OmniTagSql.Reorder, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, ids);
            Add(cmd, now);
            int updated = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            if (updated != ids.Length)
            {
                return false;
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return true;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<Guid>>> GetConversationTagIdsAsync(
        OrganizationId organizationId,
        IReadOnlyList<Guid> conversationIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(conversationIds);

        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            Dictionary<Guid, List<Guid>> grouped = [];
            using NpgsqlCommand cmd = new(OmniTagSql.GetConversationTagIds, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, conversationIds.ToArray());
            using NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                Guid conversationId = reader.GetGuid(0);
                if (!grouped.TryGetValue(conversationId, out List<Guid>? list))
                {
                    list = [];
                    grouped[conversationId] = list;
                }

                list.Add(reader.GetGuid(1));
            }

            Dictionary<Guid, IReadOnlyList<Guid>> result = new(grouped.Count);
            foreach (KeyValuePair<Guid, List<Guid>> pair in grouped)
            {
                result[pair.Key] = pair.Value;
            }

            return result;
        }
    }

    /// <inheritdoc />
    public async Task<bool> SetConversationTagsAsync(
        OrganizationId organizationId,
        Guid conversationId,
        IReadOnlyList<Guid> tagIds,
        MemberId by,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tagIds);

        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            Guid[] tags = [.. tagIds.Distinct()];
            if (await CountAsync(session, OmniTagSql.CountConversations, organizationId, [conversationId], ct).ConfigureAwait(false) != 1
                || await CountAsync(session, OmniTagSql.CountTags, organizationId, tags, ct).ConfigureAwait(false) != tags.Length)
            {
                return false;
            }

            using (NpgsqlCommand delete = new(OmniTagSql.DeleteConversationTagsExcept, session.Connection, session.Transaction))
            {
                Add(delete, organizationId.Value);
                Add(delete, conversationId);
                Add(delete, tags);
                _ = await delete.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            using (NpgsqlCommand insert = new(OmniTagSql.InsertConversationTags, session.Connection, session.Transaction))
            {
                Add(insert, organizationId.Value);
                Add(insert, conversationId);
                Add(insert, tags);
                Add(insert, by.Value);
                Add(insert, now);
                _ = await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return true;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>?> BulkTagAsync(
        OrganizationId organizationId,
        IReadOnlyList<Guid> conversationIds,
        IReadOnlyList<Guid> addTagIds,
        IReadOnlyList<Guid> removeTagIds,
        MemberId by,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(conversationIds);
        ArgumentNullException.ThrowIfNull(addTagIds);
        ArgumentNullException.ThrowIfNull(removeTagIds);

        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            Guid[] conversations = [.. conversationIds.Distinct()];
            Guid[] add = [.. addTagIds.Distinct()];
            Guid[] remove = [.. removeTagIds.Distinct()];
            Guid[] allTags = [.. add.Concat(remove).Distinct()];
            if (await CountAsync(session, OmniTagSql.CountConversations, organizationId, conversations, ct).ConfigureAwait(false) != conversations.Length
                || await CountAsync(session, OmniTagSql.CountTags, organizationId, allTags, ct).ConfigureAwait(false) != allTags.Length)
            {
                return null;
            }

            HashSet<Guid> changed = [];
            if (remove.Length > 0)
            {
                using NpgsqlCommand delete = new(OmniTagSql.BulkDelete, session.Connection, session.Transaction);
                Add(delete, organizationId.Value);
                Add(delete, conversations);
                Add(delete, remove);
                await CollectAsync(delete, changed, ct).ConfigureAwait(false);
            }

            if (add.Length > 0)
            {
                using NpgsqlCommand insert = new(OmniTagSql.BulkInsert, session.Connection, session.Transaction);
                Add(insert, organizationId.Value);
                Add(insert, conversations);
                Add(insert, add);
                Add(insert, by.Value);
                Add(insert, now);
                await CollectAsync(insert, changed, ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return [.. changed];
        }
    }

    private static void Add(NpgsqlCommand cmd, object value)
        => _ = cmd.Parameters.AddWithValue(value);

    private static async Task<long> CountActiveAsync(OrganizationDbSession session, OrganizationId organizationId, CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(OmniTagSql.CountActive, session.Connection, session.Transaction);
        Add(cmd, organizationId.Value);
        return (long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L);
    }

    private static async Task<long> CountAsync(
        OrganizationDbSession session,
        string sql,
        OrganizationId organizationId,
        Guid[] ids,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(sql, session.Connection, session.Transaction);
        Add(cmd, organizationId.Value);
        Add(cmd, ids);
        return (long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L);
    }

    private static async Task<OmniTagRecord?> GetLockedAsync(OrganizationDbSession session, OrganizationId organizationId, Guid tagId, CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(OmniTagSql.GetTag, session.Connection, session.Transaction);
        Add(cmd, organizationId.Value);
        Add(cmd, tagId);
        IReadOnlyList<OmniTagRecord> rows = await ReadTagsAsync(cmd, ct).ConfigureAwait(false);
        return rows.Count == 0 ? null : rows[0];
    }

    private static async Task CollectAsync(NpgsqlCommand cmd, HashSet<Guid> target, CancellationToken ct)
    {
        using NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            _ = target.Add(reader.GetGuid(0));
        }
    }

    private static async Task<IReadOnlyList<OmniTagRecord>> ReadTagsAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        List<OmniTagRecord> rows = [];
        using NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            rows.Add(new OmniTagRecord
            {
                Id = reader.GetGuid(0),
                Name = reader.GetString(1),
                ColorArgb = (uint)reader.GetInt64(2),
                SortOrder = reader.GetInt32(3),
                Archived = reader.GetBoolean(4),
                CreatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(5, ct).ConfigureAwait(false),
                UpdatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(6, ct).ConfigureAwait(false),
            });
        }

        return rows;
    }
}
