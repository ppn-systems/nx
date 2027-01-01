// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Deals;
using Nx.Domain.Omnichannel.FollowUps;
using Nx.Domain.Omnichannel.Inbox;
using Nx.Infrastructure.Persistence.Identity.Audit;
using Nx.Infrastructure.Persistence.Omnichannel.Deals;
using Nx.Infrastructure.Persistence.Omnichannel.FollowUps;

namespace Nx.Infrastructure.Persistence.Omnichannel.Inbox;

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
            NpgsqlBatchCommand first = session.CreateFirstCommand(memberId.IsEmpty ? InboxQuerySql.GetEventRows : InboxQuerySql.GetRows);
            Add(first, organizationId.Value);
            if (!memberId.IsEmpty)
            {
                Add(first, memberId.Value);
            }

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

                return await ReadProfileRowAsync(reader, ct).ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PhoneDuplicate>> ListPhoneDuplicatesAsync(
        OrganizationId organizationId,
        MemberId memberId,
        bool applyVisibility,
        Guid contactId,
        int limit,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(InboxQuerySql.ListPhoneDuplicates);
            Add(first, organizationId.Value);
            Add(first, memberId.Value);
            Add(first, applyVisibility);
            Add(first, contactId);
            Add(first, limit);

            List<PhoneDuplicate> duplicates = [];
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    duplicates.Add(new PhoneDuplicate(
                        reader.GetGuid(0),
                        reader.GetString(1),
                        reader.GetGuid(2),
                        reader.GetGuid(3),
                        (ChannelKind)reader.GetInt16(4)));
                }
            }

            return duplicates;
        }
    }

    /// <inheritdoc />
    public async Task<UpdateContactOutcome> UpdateContactAsync(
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
            // The update waits for a merge that holds the row and then judges the row the merge left.
            int written;
            using (NpgsqlCommand update = new(InboxQuerySql.UpdateContact, session.Connection, session.Transaction))
            {
                Add(update, organizationId.Value);
                Add(update, contactId);
                Add(update, displayNameOverride);
                Add(update, phone);
                Add(update, now);
                written = await update.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            if (written == 0)
            {
                bool merged = await IsMergedAsync(session, organizationId, contactId, ct).ConfigureAwait(false);
                return new UpdateContactOutcome(merged ? OpStatus.Conflict : OpStatus.NotFound, null);
            }

            ContactProfile? profile = await ReadProfileAsync(session, organizationId, contactId, ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return new UpdateContactOutcome(OpStatus.Ok, profile);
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

        // The roots or their conversations kept changing under concurrent writes; the caller may simply retry.
        return Rejected(OpStatus.Conflict);
    }

    // Returns null when a root changed, or a conversation joined a source, between the unlocked resolve and the locks,
    // so the caller retries with a fresh transaction.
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
            // Before any row lock: a merge moves several open deals, and an archive of a step moves them in another order.
            await DealSessionQueries.ShareStagesAsync(session, organizationId, ct).ConfigureAwait(false);

            // Plan: the requested ids plus their current roots. The conversations of the survivor and source roots are
            // locked first, then the planned contacts, each set in one statement ordered by id, so no writer can deadlock
            // with a merge.
            HashSet<Guid> plan = [.. requested];
            Dictionary<Guid, Guid> planned = await ResolveManyAsync(session, organizationId, requested, ct).ConfigureAwait(false);
            foreach (KeyValuePair<Guid, Guid> plannedRoot in planned)
            {
                _ = plan.Add(plannedRoot.Value);
            }

            HashSet<Guid> lockedConversations = [.. await ReadIdsAsync(session, InboxQuerySql.LockConversationsForMerge, organizationId, [.. planned.Values.Distinct()], ct).ConfigureAwait(false)];

            (int locked, HashSet<Guid> erased) = await LockAsync(session, organizationId, [.. plan], ct).ConfigureAwait(false);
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

            // Nothing moves onto an erased contact: its data would stay under a subject who asked for erasure.
            if (roots.Count == 0 || erased.Contains(survivorId))
            {
                return Rejected(OpStatus.Invalid);
            }

            Guid[] sourceRoots = [.. roots.Order()];

            // A conversation that joined one of them after the conversation locks would be locked out of order: start over.
            (List<Guid> current, bool hasGroup) = await ReadConversationsAsync(session, organizationId, [survivorId, .. sourceRoots], ct).ConfigureAwait(false);
            if (!lockedConversations.IsSupersetOf(current))
            {
                return null;
            }

            // A group's contact carries the group's title and members: merged, it would rename and erase a person.
            if (hasGroup)
            {
                return Rejected(OpStatus.Invalid);
            }

            Guid[] logIds = new Guid[sourceRoots.Length];
            for (int i = 0; i < logIds.Length; i++)
            {
                logIds[i] = Guid.CreateVersion7();
            }

            List<Guid> movedConversations = [];
            using (NpgsqlCommand move = new(InboxQuerySql.MoveSourcesToSurvivor, session.Connection, session.Transaction))
            {
                Add(move, organizationId.Value);
                Add(move, sourceRoots);
                Add(move, survivorId);
                Add(move, actorMemberId.Value);
                Add(move, now);
                Add(move, logIds);
                NpgsqlDataReader moved = await move.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (moved.ConfigureAwait(false))
                {
                    while (await moved.ReadAsync(ct).ConfigureAwait(false))
                    {
                        movedConversations.Add(moved.GetGuid(0));
                    }
                }
            }

            using (NpgsqlCommand phone = new(InboxQuerySql.FillSurvivorPhone, session.Connection, session.Transaction))
            {
                Add(phone, organizationId.Value);
                Add(phone, sourceRoots);
                Add(phone, survivorId);
                Add(phone, now);
                _ = await phone.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            using (NpgsqlCommand details = new(InboxQuerySql.FillSurvivorDetails, session.Connection, session.Transaction))
            {
                Add(details, organizationId.Value);
                Add(details, sourceRoots);
                Add(details, survivorId);
                Add(details, now);
                _ = await details.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            using (NpgsqlCommand mark = new(InboxQuerySql.MarkContactsMerged, session.Connection, session.Transaction))
            {
                Add(mark, organizationId.Value);
                Add(mark, sourceRoots);
                Add(mark, survivorId);
                Add(mark, now);
                _ = await mark.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            // The contacts are locked: no deal or follow-up of theirs can be opened or changed meanwhile. Deals first.
            IReadOnlyList<DealRecord> deals = await DealSessionQueries
                .MergeAsync(session, organizationId, sourceRoots, survivorId, actorMemberId.Value, now, ct)
                .ConfigureAwait(false);
            (bool followUpsChanged, FollowUpRecord? followUp) = await FollowUpSessionQueries
                .MergeAsync(session, organizationId, survivorId, sourceRoots, now, ct)
                .ConfigureAwait(false);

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
            return new MergeContactsOutcome(OpStatus.Ok, profile, movedConversations, sourceRoots, deals, followUpsChanged, followUp);
        }
    }

    private static MergeContactsOutcome Rejected(OpStatus status) => new(status, null, [], []);

    private static async Task<(int Count, HashSet<Guid> Erased)> LockAsync(OrganizationDbSession session, OrganizationId organizationId, Guid[] ids, CancellationToken ct)
    {
        int count = 0;
        HashSet<Guid> erased = [];
        using NpgsqlCommand cmd = new(InboxQuerySql.LockContactsForMerge, session.Connection, session.Transaction);
        Add(cmd, organizationId.Value);
        Add(cmd, ids);
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                count++;
                if (reader.GetBoolean(1))
                {
                    _ = erased.Add(reader.GetGuid(0));
                }
            }
        }

        return (count, erased);
    }

    private static async Task<(List<Guid> Ids, bool HasGroup)> ReadConversationsAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid[] contactIds,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(InboxQuerySql.ListConversationsOfContacts, session.Connection, session.Transaction);
        Add(cmd, organizationId.Value);
        Add(cmd, contactIds);
        List<Guid> ids = [];
        bool hasGroup = false;
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                ids.Add(reader.GetGuid(0));
                hasGroup |= reader.GetBoolean(1);
            }
        }

        return (ids, hasGroup);
    }

    private static async Task<List<Guid>> ReadIdsAsync(
        OrganizationDbSession session,
        string sql,
        OrganizationId organizationId,
        Guid[] contactIds,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(sql, session.Connection, session.Transaction);
        Add(cmd, organizationId.Value);
        Add(cmd, contactIds);
        List<Guid> ids = [];
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                ids.Add(reader.GetGuid(0));
            }
        }

        return ids;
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

    private static async Task<bool> IsMergedAsync(OrganizationDbSession session, OrganizationId organizationId, Guid contactId, CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(InboxQuerySql.IsContactMerged, session.Connection, session.Transaction);
        Add(cmd, organizationId.Value);
        Add(cmd, contactId);
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is true;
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
        using NpgsqlCommand cmd = new(InboxQuerySql.GetContactProfile, session.Connection, session.Transaction);
        Add(cmd, organizationId.Value);
        Add(cmd, contactId);
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                return null;
            }

            return await ReadProfileRowAsync(reader, ct).ConfigureAwait(false);
        }
    }

    private static async Task<ContactProfile> ReadProfileRowAsync(NpgsqlDataReader reader, CancellationToken ct)
        => new()
        {
            Id = reader.GetGuid(0),
            DisplayName = reader.GetString(1),
            Phone = reader.GetString(2),
            CreatedByMemberId = await reader.ReadNullableGuidAsync(3, ct).ConfigureAwait(false) ?? Guid.Empty,
            ConversationIds = await reader.GetFieldValueAsync<Guid[]>(4, ct).ConfigureAwait(false),
        };

    private static void Add(NpgsqlCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);

    private static void Add(NpgsqlBatchCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);
}
