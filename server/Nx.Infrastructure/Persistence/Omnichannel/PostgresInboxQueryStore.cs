// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Inbox;
using Nx.Infrastructure.Persistence.Identity;

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>
/// PostgreSQL implementation of <see cref="IInboxQueryStore"/>: static parameterized statements running under forced
/// row-level security.
/// </summary>
public sealed class PostgresInboxQueryStore : IInboxQueryStore
{
    private const int MaxVisibilityIds = 100;
    private const int MaxMergeAttempts = 4;

    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresInboxQueryStore"/>.</summary>
    public PostgresInboxQueryStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ConversationSummary>> GetRowsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        IReadOnlyList<Guid> conversationIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(conversationIds);
        if (conversationIds.Count == 0)
        {
            return [];
        }

        OrganizationDbSession session = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(InboxQuerySql.GetRows);
            Add(first, organizationId.Value);
            Add(first, memberId.Value);
            Add(first, (Guid[])[.. conversationIds]);
            return await ReadRowsAsync(session, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> ListVisibleConversationIdsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        bool applyVisibility,
        IReadOnlyList<Guid> conversationIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(conversationIds);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(conversationIds.Count, MaxVisibilityIds);
        if (conversationIds.Count == 0)
        {
            return [];
        }

        OrganizationDbSession session = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(InboxQuerySql.ListVisibleConversationIds);
            Add(first, organizationId.Value);
            Add(first, memberId.Value);
            Add(first, applyVisibility);
            Add(first, (Guid[])[.. conversationIds]);

            List<Guid> ids = new(conversationIds.Count);
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    ids.Add(reader.GetGuid(0));
                }
            }

            return ids;
        }
    }

    /// <inheritdoc />
    public async Task<ContactProfile?> GetContactAsync(OrganizationId organizationId, Guid contactId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(InboxQuerySql.GetContactProfile);
            Add(first, organizationId.Value);
            Add(first, contactId);

            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    return null;
                }

                return new ContactProfile
                {
                    Id = reader.GetGuid(0),
                    DisplayName = reader.GetString(1),
                    ProviderDisplayName = reader.GetString(2),
                    Phone = reader.GetString(3),
                    PhoneSource = reader.GetInt16(4),
                    AvatarObjectId = await reader.ReadNullableGuidAsync(5, ct).ConfigureAwait(false),
                    UpdatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(6, ct).ConfigureAwait(false),
                    ConversationIds = await reader.GetFieldValueAsync<Guid[]>(7, ct).ConfigureAwait(false),
                };
            }
        }
    }

    /// <inheritdoc />
    public async Task<ContactProfile?> UpdateContactAsync(
        OrganizationId organizationId,
        Guid contactId,
        string? displayNameOverride,
        string? phone,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            Guid? survivor = await ResolveAsync(session, organizationId, contactId, ct).ConfigureAwait(false);
            if (survivor is not { } id)
            {
                return null;
            }

            using (NpgsqlCommand update = new(InboxQuerySql.UpdateContact, session.Connection, session.Transaction))
            {
                Add(update, organizationId.Value);
                Add(update, id);
                Add(update, displayNameOverride);
                Add(update, phone);
                Add(update, now);
                _ = await update.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            ContactProfile? profile = await ReadProfileAsync(session, organizationId, id, ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return profile;
        }
    }

    /// <inheritdoc />
    public async Task<MergeContactsOutcome> MergeContactsAsync(
        OrganizationId organizationId,
        MemberId actorMemberId,
        Guid targetContactId,
        IReadOnlyList<Guid> sourceContactIds,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(sourceContactIds);

        Guid[] requested = [.. sourceContactIds.Append(targetContactId).Distinct()];
        for (int attempt = 0; attempt < MaxMergeAttempts; attempt++)
        {
            MergeContactsOutcome? outcome = await this.TryMergeAsync(organizationId, actorMemberId, targetContactId, sourceContactIds, requested, now, ct).ConfigureAwait(false);
            if (outcome is not null)
            {
                return outcome;
            }
        }

        // The roots kept changing under concurrent merges; the caller may simply retry.
        return Rejected(OpStatus.Conflict);
    }

    // Returns null when a root changed between the unlocked resolve and the lock, so the caller retries with a fresh transaction.
    private async Task<MergeContactsOutcome?> TryMergeAsync(
        OrganizationId organizationId,
        MemberId actorMemberId,
        Guid targetContactId,
        IReadOnlyList<Guid> sourceContactIds,
        Guid[] requested,
        DateTimeOffset now,
        CancellationToken ct)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            // Plan: the requested ids plus their current roots, locked together in one statement ordered by id, so every
            // concurrent merge takes its locks in the same order and none can deadlock.
            HashSet<Guid> plan = [.. requested];
            Dictionary<Guid, Guid> planned = await ResolveManyAsync(session, organizationId, requested, ct).ConfigureAwait(false);
            foreach (KeyValuePair<Guid, Guid> plannedRoot in planned)
            {
                _ = plan.Add(plannedRoot.Value);
            }

            int locked = await LockAsync(session, organizationId, [.. plan], ct).ConfigureAwait(false);
            if (locked != plan.Count)
            {
                // A requested id is unknown or belongs to another organization (roots are never deleted).
                return Rejected(OpStatus.NotFound);
            }

            // Re-resolve under the lock: a root that changed in between means the plan is stale, so retry.
            HashSet<Guid> distinctIds = [targetContactId];
            foreach (Guid source in sourceContactIds)
            {
                _ = distinctIds.Add(source);
            }

            Guid[] distinctArray = new Guid[distinctIds.Count];
            distinctIds.CopyTo(distinctArray);
            Dictionary<Guid, Guid> resolvedRoots = await ResolveManyAsync(session, organizationId, distinctArray, ct).ConfigureAwait(false);
            if (!resolvedRoots.TryGetValue(targetContactId, out Guid survivorId))
            {
                return Rejected(OpStatus.NotFound);
            }

            HashSet<Guid> roots = [];
            foreach (Guid source in sourceContactIds)
            {
                if (!resolvedRoots.TryGetValue(source, out Guid resolved))
                {
                    return Rejected(OpStatus.NotFound);
                }

                if (resolved != survivorId)
                {
                    _ = roots.Add(resolved);
                }
            }

            if (!plan.Contains(survivorId) || !roots.IsSubsetOf(plan))
            {
                return null;
            }

            if (roots.Count == 0)
            {
                return Rejected(OpStatus.Invalid);
            }

            Guid[] sourceRoots = [.. roots.Order()];

            List<Guid> movedConversations = [];
            foreach (Guid sourceRoot in sourceRoots)
            {
                List<Guid> identities = await MoveAsync(session, InboxQuerySql.MoveIdentitiesToSurvivor, organizationId, sourceRoot, survivorId, ct).ConfigureAwait(false);
                List<Guid> conversations = await MoveAsync(session, InboxQuerySql.MoveConversationsToSurvivor, organizationId, sourceRoot, survivorId, ct).ConfigureAwait(false);
                movedConversations.AddRange(conversations);

                using NpgsqlCommand log = new(InboxQuerySql.InsertMergeLog, session.Connection, session.Transaction);
                Add(log, organizationId.Value);
                Add(log, Guid.CreateVersion7());
                Add(log, survivorId);
                Add(log, sourceRoot);
                Add(log, actorMemberId.Value);
                Add(log, identities.ToArray());
                Add(log, conversations.ToArray());
                Add(log, now);
                _ = await log.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            using (NpgsqlCommand phone = new(InboxQuerySql.FillSurvivorPhone, session.Connection, session.Transaction))
            {
                Add(phone, organizationId.Value);
                Add(phone, sourceRoots);
                Add(phone, survivorId);
                Add(phone, now);
                _ = await phone.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            using (NpgsqlCommand mark = new(InboxQuerySql.MarkContactsMerged, session.Connection, session.Transaction))
            {
                Add(mark, organizationId.Value);
                Add(mark, sourceRoots);
                Add(mark, survivorId);
                Add(mark, now);
                _ = await mark.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            // Ids and counts only: never names, phones or provider ids.
            string detail = string.Concat(
                "{\"survivorId\":\"",
                survivorId.ToString("D"),
                "\",\"mergedIds\":[",
                string.Join(',', sourceRoots.Select(static id => string.Concat("\"", id.ToString("D"), "\""))),
                "],\"conversationCount\":",
                movedConversations.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "}");
            AuditLogEntry entry = AuditLogEntry.Create(
                organizationId,
                actorMemberId,
                AuditAction.ContactsMerged,
                now,
                detailJson: detail,
                targetKind: AuditTargetKind.None,
                targetId: survivorId);
            await AuditLogWriter.InsertAuditLogAsync(session, organizationId, entry, ct).ConfigureAwait(false);

            ContactProfile? profile = await ReadProfileAsync(session, organizationId, survivorId, ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return new MergeContactsOutcome(OpStatus.Ok, profile, movedConversations, sourceRoots);
        }
    }

    private static MergeContactsOutcome Rejected(OpStatus status) => new(status, null, [], []);

    private static async Task<int> LockAsync(OrganizationDbSession session, OrganizationId organizationId, Guid[] ids, CancellationToken ct)
    {
        int count = 0;
        using NpgsqlCommand cmd = new(InboxQuerySql.LockContactsForMerge, session.Connection, session.Transaction);
        Add(cmd, organizationId.Value);
        Add(cmd, ids);
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                count++;
            }
        }

        return count;
    }

    private static async Task<List<Guid>> MoveAsync(
        OrganizationDbSession session,
        string sql,
        OrganizationId organizationId,
        Guid sourceRoot,
        Guid survivorId,
        CancellationToken ct)
    {
        List<Guid> moved = [];
        using NpgsqlCommand cmd = new(sql, session.Connection, session.Transaction);
        Add(cmd, organizationId.Value);
        Add(cmd, sourceRoot);
        Add(cmd, survivorId);
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                moved.Add(reader.GetGuid(0));
            }
        }

        return moved;
    }

    private static async Task<List<ConversationSummary>> ReadRowsAsync(OrganizationDbSession session, CancellationToken ct)
    {
        List<ConversationSummary> rows = [];
        NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                rows.Add(await OmnichannelDataReaderMapper.ReadSummaryAsync(reader, ct).ConfigureAwait(false));
            }
        }

        return rows;
    }

    private static async Task<Guid?> ResolveAsync(OrganizationDbSession session, OrganizationId organizationId, Guid contactId, CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(InboxQuerySql.ResolveContact, session.Connection, session.Transaction);
        Add(cmd, organizationId.Value);
        Add(cmd, contactId);
        object? id = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return id is Guid found ? found : null;
    }

    private static async Task<Dictionary<Guid, Guid>> ResolveManyAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid[] contactIds,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(InboxQuerySql.ResolveContacts, session.Connection, session.Transaction);
        Add(cmd, organizationId.Value);
        Add(cmd, contactIds);
        Dictionary<Guid, Guid> roots = [];
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                roots[reader.GetGuid(0)] = reader.GetGuid(1);
            }
        }

        return roots;
    }

    private static async Task<ContactProfile?> ReadProfileAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid contactId,
        CancellationToken ct)
    {
        Guid? survivor = await ResolveAsync(session, organizationId, contactId, ct).ConfigureAwait(false);
        if (survivor is not { } id)
        {
            return null;
        }

        string displayName;
        string providerName;
        string phone;
        short phoneSource;
        Guid? avatar;
        DateTimeOffset updatedAt;
        using (NpgsqlCommand cmd = new(InboxQuerySql.GetContact, session.Connection, session.Transaction))
        {
            Add(cmd, organizationId.Value);
            Add(cmd, id);
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    return null;
                }

                displayName = reader.GetString(1);
                providerName = reader.GetString(2);
                phone = reader.GetString(3);
                phoneSource = reader.GetInt16(4);
                avatar = await reader.ReadNullableGuidAsync(5, ct).ConfigureAwait(false);
                updatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(6, ct).ConfigureAwait(false);
            }
        }

        List<Guid> conversations = [];
        using (NpgsqlCommand cmd = new(InboxQuerySql.ListContactConversationIds, session.Connection, session.Transaction))
        {
            Add(cmd, organizationId.Value);
            Add(cmd, id);
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    conversations.Add(reader.GetGuid(0));
                }
            }
        }

        return new ContactProfile
        {
            Id = id,
            DisplayName = displayName,
            ProviderDisplayName = providerName,
            Phone = phone,
            PhoneSource = phoneSource,
            AvatarObjectId = avatar,
            ConversationIds = conversations,
            UpdatedAt = updatedAt,
        };
    }

    private static void Add(NpgsqlCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);

    private static void Add(NpgsqlBatchCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);
}
