// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Omnichannel.Tags;
using Nx.Infrastructure.Persistence.Identity.Audit;

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>
/// PostgreSQL implementation of <see cref="ITagStore"/>: hand-written AOT-safe Npgsql commands under forced
/// row-level security. Tags are a catalog plus a join table; archived tags stay attached to conversations.
/// </summary>
public sealed class PostgresTagStore : ITagStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresTagStore"/>.</summary>
    public PostgresTagStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<TagRecord>> ListAsync(OrganizationId organizationId, bool includeArchived, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(includeArchived ? TagSql.ListAll : TagSql.ListActive, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            return await ReadTagsAsync(cmd, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<TagUpsertResult> UpsertAsync(
        OrganizationId organizationId,
        Guid tagId,
        string name,
        uint colorArgb,
        MemberId by,
        int maxActive,
        DateTimeOffset now,
        AuditLogEntry? audit = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(name);

        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            try
            {
                TagRecord? stored;
                if (tagId == Guid.Empty)
                {
                    if (await CountActiveAsync(session, organizationId, ct).ConfigureAwait(false) >= maxActive)
                    {
                        return new TagUpsertResult(TagWriteStatus.LimitReached, null);
                    }

                    using NpgsqlCommand insert = new(TagSql.InsertTag, session.Connection, session.Transaction);
                    Add(insert, organizationId.Value);
                    Add(insert, Guid.CreateVersion7());
                    Add(insert, name);
                    Add(insert, (long)colorArgb);
                    Add(insert, now);
                    Add(insert, by.Value);
                    stored = (await ReadTagsAsync(insert, ct).ConfigureAwait(false))[0];
                    await WriteAuditAsync(session, organizationId, audit, stored.Id, ct).ConfigureAwait(false);
                }
                else
                {
                    TagRecord? current = await GetLockedAsync(session, organizationId, tagId, ct).ConfigureAwait(false);
                    if (current is null)
                    {
                        return new TagUpsertResult(TagWriteStatus.NotFound, null);
                    }

                    using NpgsqlCommand update = new(TagSql.UpdateTag, session.Connection, session.Transaction);
                    Add(update, organizationId.Value);
                    Add(update, tagId);
                    Add(update, name);
                    Add(update, (long)colorArgb);
                    Add(update, now);
                    stored = (await ReadTagsAsync(update, ct).ConfigureAwait(false))[0];
                    if (!string.Equals(current.Name, name, StringComparison.Ordinal) || current.ColorArgb != colorArgb)
                    {
                        await WriteAuditAsync(session, organizationId, audit, tagId, ct).ConfigureAwait(false);
                    }
                }

                await session.CommitAsync(ct).ConfigureAwait(false);
                return new TagUpsertResult(TagWriteStatus.Ok, stored);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                return new TagUpsertResult(TagWriteStatus.Conflict, null);
            }
        }
    }

    /// <inheritdoc />
    public async Task<TagWriteStatus> SetArchivedAsync(
        OrganizationId organizationId,
        Guid tagId,
        bool archived,
        int maxActive,
        DateTimeOffset now,
        AuditLogEntry? audit = null,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            try
            {
                TagRecord? current = await GetLockedAsync(session, organizationId, tagId, ct).ConfigureAwait(false);
                if (current is null)
                {
                    return TagWriteStatus.NotFound;
                }

                if (current.Archived == archived)
                {
                    return TagWriteStatus.Ok;
                }

                if (!archived && await CountActiveAsync(session, organizationId, ct).ConfigureAwait(false) >= maxActive)
                {
                    return TagWriteStatus.LimitReached;
                }

                using NpgsqlCommand cmd = new(TagSql.SetArchived, session.Connection, session.Transaction);
                Add(cmd, organizationId.Value);
                Add(cmd, tagId);
                Add(cmd, archived);
                Add(cmd, now);
                _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                await WriteAuditAsync(session, organizationId, audit, tagId, ct).ConfigureAwait(false);
                await session.CommitAsync(ct).ConfigureAwait(false);
                return TagWriteStatus.Ok;
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                return TagWriteStatus.Conflict;
            }
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<Guid>>> GetConversationTagIdsAsync(
        OrganizationId organizationId,
        IReadOnlyList<Guid> conversationIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(conversationIds);

        OrganizationDbSession session = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            Dictionary<Guid, List<Guid>> grouped = [];
            NpgsqlBatchCommand first = session.CreateFirstCommand(TagSql.GetConversationTagIds);
            Add(first, organizationId.Value);
            Add(first, conversationIds.ToArray());
            using NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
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
    public async Task<TagAssignmentResult> SetConversationTagsAsync(
        OrganizationId organizationId,
        Guid conversationId,
        IReadOnlyList<Guid> tagIds,
        MemberId by,
        int maxPerConversation,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tagIds);

        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            Guid[] tags = [.. tagIds.Distinct()];
            if (await LockConversationsAsync(session, organizationId, [conversationId], ct).ConfigureAwait(false) != 1
                || await CountAsync(session, TagSql.CountTags, organizationId, tags, ct).ConfigureAwait(false) != tags.Length)
            {
                return new TagAssignmentResult(TagWriteStatus.NotFound, []);
            }

            int removed;
            using (NpgsqlCommand delete = new(TagSql.DeleteActiveConversationTagsExcept, session.Connection, session.Transaction))
            {
                Add(delete, organizationId.Value);
                Add(delete, conversationId);
                Add(delete, tags);
                removed = await delete.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            int added;
            using (NpgsqlCommand insert = new(TagSql.InsertConversationTags, session.Connection, session.Transaction))
            {
                Add(insert, organizationId.Value);
                Add(insert, conversationId);
                Add(insert, tags);
                Add(insert, by.Value);
                Add(insert, now);
                added = await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            // Disposing the session without a commit rolls the write back. A requested tag that is still missing was
            // archived before the insert: it is not an active tag any more, so nothing is stored.
            if (!await AllAttachedAsync(session, organizationId, [conversationId], tags, ct).ConfigureAwait(false))
            {
                return new TagAssignmentResult(TagWriteStatus.NotFound, []);
            }

            if (added > 0 && await IsOverTagLimitAsync(session, organizationId, [conversationId], maxPerConversation, ct).ConfigureAwait(false))
            {
                return new TagAssignmentResult(TagWriteStatus.LimitReached, []);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return new TagAssignmentResult(TagWriteStatus.Ok, removed + added > 0 ? [conversationId] : []);
        }
    }

    /// <inheritdoc />
    public async Task<TagAssignmentResult> BulkTagAsync(
        OrganizationId organizationId,
        IReadOnlyList<Guid> conversationIds,
        IReadOnlyList<Guid> addTagIds,
        IReadOnlyList<Guid> removeTagIds,
        MemberId by,
        int maxPerConversation,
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
            if (await LockConversationsAsync(session, organizationId, conversations, ct).ConfigureAwait(false) != conversations.Length
                || await CountAsync(session, TagSql.CountTags, organizationId, allTags, ct).ConfigureAwait(false) != allTags.Length)
            {
                return new TagAssignmentResult(TagWriteStatus.NotFound, []);
            }

            HashSet<Guid> changed = [];
            if (remove.Length > 0)
            {
                using NpgsqlCommand delete = new(TagSql.BulkDelete, session.Connection, session.Transaction);
                Add(delete, organizationId.Value);
                Add(delete, conversations);
                Add(delete, remove);
                await CollectAsync(delete, changed, ct).ConfigureAwait(false);
            }

            if (add.Length > 0)
            {
                HashSet<Guid> grown = [];
                using NpgsqlCommand insert = new(TagSql.BulkInsert, session.Connection, session.Transaction);
                Add(insert, organizationId.Value);
                Add(insert, conversations);
                Add(insert, add);
                Add(insert, by.Value);
                Add(insert, now);
                await CollectAsync(insert, grown, ct).ConfigureAwait(false);
                if (!await AllAttachedAsync(session, organizationId, conversations, add, ct).ConfigureAwait(false))
                {
                    return new TagAssignmentResult(TagWriteStatus.NotFound, []);
                }

                if (grown.Count > 0
                    && await IsOverTagLimitAsync(session, organizationId, [.. grown], maxPerConversation, ct).ConfigureAwait(false))
                {
                    return new TagAssignmentResult(TagWriteStatus.LimitReached, []);
                }

                changed.UnionWith(grown);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return new TagAssignmentResult(TagWriteStatus.Ok, [.. changed]);
        }
    }

    private static Task WriteAuditAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        AuditLogEntry? audit,
        Guid tagId,
        CancellationToken ct)
        => audit is null
            ? Task.CompletedTask
            : AuditLogWriter.InsertAuditLogAsync(session, organizationId, audit with { TargetId = tagId }, ct);

    private static void Add(NpgsqlCommand cmd, object value)
        => _ = cmd.Parameters.AddWithValue(value);

    private static void Add(NpgsqlBatchCommand cmd, object value)
        => _ = cmd.Parameters.AddWithValue(value);

    private static async Task<long> CountActiveAsync(OrganizationDbSession session, OrganizationId organizationId, CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(TagSql.CountActive, session.Connection, session.Transaction);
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

    private static async Task<bool> AllAttachedAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid[] conversationIds,
        Guid[] tagIds,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(TagSql.CountAttached, session.Connection, session.Transaction);
        Add(cmd, organizationId.Value);
        Add(cmd, conversationIds);
        Add(cmd, tagIds);
        return (long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L) == (long)conversationIds.Length * tagIds.Length;
    }

    private static async Task<int> LockConversationsAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid[] conversationIds,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(TagSql.LockConversations, session.Connection, session.Transaction);
        Add(cmd, organizationId.Value);
        Add(cmd, conversationIds);
        HashSet<Guid> locked = [];
        await CollectAsync(cmd, locked, ct).ConfigureAwait(false);
        return locked.Count;
    }

    private static async Task<bool> IsOverTagLimitAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid[] conversationIds,
        int maxPerConversation,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(TagSql.CountConversationsOverTagLimit, session.Connection, session.Transaction);
        Add(cmd, organizationId.Value);
        Add(cmd, conversationIds);
        Add(cmd, (long)maxPerConversation);
        return (long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L) > 0;
    }

    private static async Task<TagRecord?> GetLockedAsync(OrganizationDbSession session, OrganizationId organizationId, Guid tagId, CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(TagSql.GetTag, session.Connection, session.Transaction);
        Add(cmd, organizationId.Value);
        Add(cmd, tagId);
        IReadOnlyList<TagRecord> rows = await ReadTagsAsync(cmd, ct).ConfigureAwait(false);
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

    private static async Task<IReadOnlyList<TagRecord>> ReadTagsAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        List<TagRecord> rows = [];
        using NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            rows.Add(new TagRecord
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
