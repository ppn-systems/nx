// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Inbox;

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>
/// PostgreSQL implementation of <see cref="IInboxQueryStore"/>: one static parameterized statement per sort order
/// (search text is a parameter only) running under forced row-level security.
/// </summary>
public sealed class PostgresInboxQueryStore : IInboxQueryStore
{
    private const int MaxLimit = 100;
    private const int MaxVisibilityIds = 100;

    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresInboxQueryStore"/>.</summary>
    public PostgresInboxQueryStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<InboxPage> QueryAsync(
        OrganizationId organizationId,
        MemberId memberId,
        bool applyVisibility,
        InboxQuery query,
        long cursorSortKeyUnixMs,
        Guid cursorConversationId,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, MaxLimit);
        ArgumentOutOfRangeException.ThrowIfNegative(cursorSortKeyUnixMs);

        Guid[] accounts = [.. query.ChannelAccountIds];
        short[] states = new short[query.States.Count];
        for (int i = 0; i < states.Length; i++)
        {
            states[i] = (short)query.States[i];
        }

        OrganizationDbSession session = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            bool byWaiting = query.Sort == ConversationSort.WaitingLongest;
            NpgsqlBatchCommand first = session.CreateFirstCommand(
                byWaiting ? InboxQuerySql.QueryByWaiting : InboxQuerySql.QueryByLastMessage);
            Add(first, organizationId.Value);                     // $1
            Add(first, memberId.Value);                           // $2
            Add(first, applyVisibility);                          // $3
            Add(first, accounts);                                 // $4
            Add(first, states);                                   // $5
            Add(first, (short)query.Assignee);                    // $6
            Add(first, query.AssigneeMemberId);                   // $7
            Add(first, (Guid[])[.. query.TagIds]);                // $8
            Add(first, query.TagMatchAll);                        // $9
            Add(first, query.UnreadOnly);                         // $10
            Add(first, (short)query.Reply);                       // $11
            Add(first, (short)query.Phone);                       // $12
            Add(first, query.From);                               // $13
            Add(first, query.To);                                 // $14
            Add(first, query.Text);                               // $15
            Add(first, cursorSortKeyUnixMs);                      // $16
            Add(first, cursorConversationId);                     // $17
            Add(first, limit + 1);                                // $18

            List<ConversationSummary> rows = await ReadRowsAsync(session, ct).ConfigureAwait(false);
            bool hasMore = rows.Count > limit;
            if (hasMore)
            {
                rows.RemoveAt(rows.Count - 1);
            }

            return new InboxPage(rows, hasMore);
        }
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
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            return await ReadProfileAsync(session, organizationId, contactId, ct).ConfigureAwait(false);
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
    public async Task<IReadOnlyList<Guid>> BulkMarkReadAsync(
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
            NpgsqlBatchCommand first = session.CreateFirstCommand(InboxQuerySql.BulkMarkRead);
            Add(first, organizationId.Value);
            Add(first, (Guid[])[.. conversationIds]);
            Add(first, memberId.Value);

            List<Guid> changed = [];
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    changed.Add(reader.GetGuid(0));
                }
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return changed;
        }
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

        List<ContactIdentity> identities = [];
        using (NpgsqlCommand cmd = new(InboxQuerySql.ListContactIdentities, session.Connection, session.Transaction))
        {
            Add(cmd, organizationId.Value);
            Add(cmd, id);
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    identities.Add(new ContactIdentity(
                        reader.GetGuid(0),
                        (ChannelKind)(byte)reader.GetInt16(1),
                        reader.GetString(2),
                        await reader.GetFieldValueAsync<DateTimeOffset>(3, ct).ConfigureAwait(false)));
                }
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
            Identities = identities,
            ConversationIds = conversations,
            UpdatedAt = updatedAt,
        };
    }

    private static void Add(NpgsqlCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);

    private static void Add(NpgsqlBatchCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);
}
