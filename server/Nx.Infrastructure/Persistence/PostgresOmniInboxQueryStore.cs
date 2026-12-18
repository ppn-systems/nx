// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Inbox;

namespace Nx.Infrastructure.Persistence;

/// <summary>
/// PostgreSQL implementation of <see cref="IOmniInboxQueryStore"/>: one static parameterized statement per sort order
/// (search text is a parameter only) running under forced row-level security.
/// </summary>
public sealed class PostgresOmniInboxQueryStore : IOmniInboxQueryStore
{
    private const int MaxLimit = 100;

    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresOmniInboxQueryStore"/>.</summary>
    public PostgresOmniInboxQueryStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<OmniInboxPage> QueryAsync(
        OrganizationId organizationId,
        MemberId memberId,
        bool applyVisibility,
        OmniInboxQuery query,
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

        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            bool byWaiting = query.Sort == ConversationSort.WaitingLongest;
            using NpgsqlCommand cmd = new(
                byWaiting ? OmniInboxQuerySql.QueryByWaiting : OmniInboxQuerySql.QueryByLastMessage,
                session.Connection,
                session.Transaction);
            Add(cmd, organizationId.Value);                     // $1
            Add(cmd, memberId.Value);                           // $2
            Add(cmd, applyVisibility);                          // $3
            Add(cmd, accounts);                                 // $4
            Add(cmd, states);                                   // $5
            Add(cmd, (short)query.Assignee);                    // $6
            Add(cmd, query.AssigneeMemberId);                   // $7
            Add(cmd, (Guid[])[.. query.TagIds]);                // $8
            Add(cmd, query.TagMatchAll);                        // $9
            Add(cmd, query.UnreadOnly);                         // $10
            Add(cmd, (short)query.Reply);                       // $11
            Add(cmd, (short)query.Phone);                       // $12
            Add(cmd, query.From);                               // $13
            Add(cmd, query.To);                                 // $14
            Add(cmd, query.Text);                               // $15
            Add(cmd, cursorSortKeyUnixMs);                      // $16
            Add(cmd, cursorConversationId);                     // $17
            Add(cmd, limit + 1);                                // $18

            List<OmniInboxRow> rows = await ReadRowsAsync(cmd, ct).ConfigureAwait(false);
            bool hasMore = rows.Count > limit;
            if (hasMore)
            {
                rows.RemoveAt(rows.Count - 1);
            }

            return new OmniInboxPage(rows, hasMore);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OmniInboxRow>> GetRowsAsync(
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

        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmniInboxQuerySql.GetRows, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, memberId.Value);
            Add(cmd, (Guid[])[.. conversationIds]);
            return await ReadRowsAsync(cmd, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<OmniContactProfile?> GetContactAsync(OrganizationId organizationId, Guid contactId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            return await ReadProfileAsync(session, organizationId, contactId, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<OmniContactProfile?> UpdateContactAsync(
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

            using (NpgsqlCommand update = new(OmniInboxQuerySql.UpdateContact, session.Connection, session.Transaction))
            {
                Add(update, organizationId.Value);
                Add(update, id);
                Add(update, displayNameOverride);
                Add(update, phone);
                Add(update, now);
                _ = await update.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            OmniContactProfile? profile = await ReadProfileAsync(session, organizationId, id, ct).ConfigureAwait(false);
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

        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmniInboxQuerySql.BulkMarkRead, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, (Guid[])[.. conversationIds]);
            Add(cmd, memberId.Value);

            List<Guid> changed = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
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

    private static async Task<List<OmniInboxRow>> ReadRowsAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        List<OmniInboxRow> rows = [];
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                OmniConversationSummary summary = await OmnichannelDataReaderMapper.ReadSummaryAsync(reader, ct).ConfigureAwait(false);
                bool hasPhone = reader.GetBoolean(21);
                DateTimeOffset? lastOutbound = await reader.ReadNullableDateTimeOffsetAsync(22, ct).ConfigureAwait(false);
                rows.Add(new OmniInboxRow(summary, hasPhone, lastOutbound));
            }
        }

        return rows;
    }

    private static async Task<Guid?> ResolveAsync(OrganizationDbSession session, OrganizationId organizationId, Guid contactId, CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(OmniInboxQuerySql.ResolveContact, session.Connection, session.Transaction);
        Add(cmd, organizationId.Value);
        Add(cmd, contactId);
        object? id = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return id is Guid found ? found : null;
    }

    private static async Task<OmniContactProfile?> ReadProfileAsync(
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
        using (NpgsqlCommand cmd = new(OmniInboxQuerySql.GetContact, session.Connection, session.Transaction))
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

        List<OmniContactIdentity> identities = [];
        using (NpgsqlCommand cmd = new(OmniInboxQuerySql.ListContactIdentities, session.Connection, session.Transaction))
        {
            Add(cmd, organizationId.Value);
            Add(cmd, id);
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    identities.Add(new OmniContactIdentity(
                        reader.GetGuid(0),
                        (ChannelKind)(byte)reader.GetInt16(1),
                        reader.GetString(2),
                        await reader.GetFieldValueAsync<DateTimeOffset>(3, ct).ConfigureAwait(false)));
                }
            }
        }

        List<Guid> conversations = [];
        using (NpgsqlCommand cmd = new(OmniInboxQuerySql.ListContactConversationIds, session.Connection, session.Transaction))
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

        return new OmniContactProfile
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
}
