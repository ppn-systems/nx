// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Infrastructure.Persistence.DataSubjects;

namespace Nx.Infrastructure.Persistence.Omnichannel.Inbox;

/// <summary>
/// PostgreSQL implementation of <see cref="IContactAvatarStore"/> for contact avatars, using hand-written AOT-safe Npgsql commands
/// and transaction-scoped <c>FORCE ROW LEVEL SECURITY</c> via <see cref="OrganizationDbSession"/>.
/// </summary>
public sealed class PostgresContactAvatarStore : IContactAvatarStore
{
    private readonly NpgsqlDataSource _dataSource;

    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a new <see cref="PostgresContactAvatarStore"/>.</summary>
    public PostgresContactAvatarStore(NpgsqlDataSource dataSource, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<ContactAvatarState?> GetContactAvatarStateAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        string providerUserId,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(providerUserId);

        OrganizationDbSession session = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(ContactAvatarSql.GetContactAvatarState);
            Add(first, organizationId.Value);
            Add(first, channelAccountId);
            Add(first, providerUserId);

            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    return null;
                }

                string? hash = await reader.IsDBNullAsync(1, ct).ConfigureAwait(false) ? null : reader.GetString(1);
                return new ContactAvatarState(reader.GetGuid(0), hash);
            }
        }
    }

    /// <inheritdoc />
    public async Task<bool> SetContactAvatarAsync(
        OrganizationId organizationId,
        Guid contactId,
        Guid objectId,
        string sourceHash,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(sourceHash);

        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            Guid? replaced;
            using (NpgsqlCommand read = new(ContactAvatarSql.LockContactAvatar, session.Connection, session.Transaction))
            {
                _ = read.Parameters.AddWithValue(organizationId.Value);
                _ = read.Parameters.AddWithValue(contactId);
                replaced = await read.ExecuteScalarAsync(ct).ConfigureAwait(false) as Guid?;
            }

            using (NpgsqlCommand update = new(ContactAvatarSql.SetContactAvatar, session.Connection, session.Transaction))
            {
                _ = update.Parameters.AddWithValue(organizationId.Value);
                _ = update.Parameters.AddWithValue(contactId);
                _ = update.Parameters.AddWithValue(objectId);
                _ = update.Parameters.AddWithValue(sourceHash);
                if (await update.ExecuteScalarAsync(ct).ConfigureAwait(false) is null)
                {
                    // Refused, for example because the contact was erased meanwhile: the new picture must not stay behind.
                    await this.QueueUnreferencedAsync(session, organizationId, objectId, ct).ConfigureAwait(false);
                    await session.CommitAsync(ct).ConfigureAwait(false);
                    return false;
                }
            }

            if (replaced is { } old && old != objectId)
            {
                await this.QueueUnreferencedAsync(session, organizationId, old, ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return true;
        }
    }

    /// <inheritdoc />
    public async Task<bool> SetContactProfileNameAsync(
        OrganizationId organizationId,
        Guid contactId,
        string displayName,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);

        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand update = new(ContactAvatarSql.SetContactProfileName, session.Connection, session.Transaction);
            _ = update.Parameters.AddWithValue(organizationId.Value);
            _ = update.Parameters.AddWithValue(contactId);
            _ = update.Parameters.AddWithValue(displayName);
            bool changed = await update.ExecuteScalarAsync(ct).ConfigureAwait(false) is not null;
            await session.CommitAsync(ct).ConfigureAwait(false);
            return changed;
        }
    }

    private async Task QueueUnreferencedAsync(OrganizationDbSession session, OrganizationId organizationId, Guid objectId, CancellationToken ct)
    {
        using NpgsqlCommand queue = new(DataSubjectSql.QueueUnreferencedOmniMedia, session.Connection, session.Transaction);
        _ = queue.Parameters.AddWithValue(organizationId.Value);
        _ = queue.Parameters.AddWithValue(new[] { objectId });
        _ = queue.Parameters.AddWithValue(_timeProvider.GetUtcNow());
        _ = await queue.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static void Add(NpgsqlBatchCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);
}
