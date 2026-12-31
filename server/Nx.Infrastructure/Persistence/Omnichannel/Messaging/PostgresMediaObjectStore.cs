// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Domain.Storage;

namespace Nx.Infrastructure.Persistence.Omnichannel.Messaging;

/// <summary>
/// PostgreSQL implementation of <see cref="IMediaObjectStore"/> for media storage objects, using hand-written AOT-safe Npgsql commands
/// and transaction-scoped <c>FORCE ROW LEVEL SECURITY</c> via <see cref="OrganizationDbSession"/>.
/// </summary>
public sealed class PostgresMediaObjectStore : IMediaObjectStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresMediaObjectStore"/>.</summary>
    public PostgresMediaObjectStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<StorageObjectRecord?> GetMediaObjectAsync(OrganizationId organizationId, Guid objectId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(MediaObjectSql.GetMediaObject);
            Add(first, organizationId.Value);
            Add(first, objectId);

            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    return null;
                }

                Guid? uploaderId = await reader.ReadNullableGuidAsync(2, ct).ConfigureAwait(false);
                Guid? roomId = await reader.ReadNullableGuidAsync(3, ct).ConfigureAwait(false);
                DateTimeOffset createdAt = await reader.GetFieldValueAsync<DateTimeOffset>(12, ct).ConfigureAwait(false);
                DateTimeOffset? committedAt = await reader.ReadNullableDateTimeOffsetAsync(13, ct).ConfigureAwait(false);
                return new StorageObjectRecord
                {
                    OrganizationId = new OrganizationId(reader.GetGuid(0)),
                    Id = new StorageObjectId(reader.GetGuid(1)),
                    UploaderId = uploaderId is { } uploader ? new MemberId(uploader) : default,
                    RoomId = roomId is { } room ? new RoomId(room) : null,
                    Purpose = (StorageObjectPurpose)reader.GetInt16(4),
                    ObjectKey = reader.GetString(5),
                    OriginalFileName = reader.GetString(6),
                    ContentType = reader.GetString(7),
                    SizeBytes = reader.GetInt64(8),
                    ImageWidth = reader.GetInt32(9),
                    ImageHeight = reader.GetInt32(10),
                    Status = (StorageObjectStatus)reader.GetInt16(11),
                    CreatedAt = createdAt,
                    CommittedAt = committedAt,
                };
            }
        }
    }

    /// <inheritdoc />
    public async Task InsertOmniMediaObjectAsync(OrganizationId organizationId, StorageObjectRecord record, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (record.Purpose != StorageObjectPurpose.OmniMedia)
        {
            throw new ArgumentException("Only OmniMedia objects can be inserted without an uploader.", nameof(record));
        }

        OrganizationDbSession session = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(MediaObjectSql.InsertOmniMediaObject);
            Add(first, organizationId.Value);
            Add(first, record.Id.Value);
            Add(first, record.ObjectKey);
            Add(first, record.OriginalFileName);
            Add(first, record.ContentType);
            Add(first, record.SizeBytes);
            Add(first, record.ImageWidth);
            Add(first, record.ImageHeight);
            Add(first, record.CreatedAt);
            _ = await session.ExecuteFirstNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<OutboundAttachment?> GetOutboundAttachmentAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(MediaObjectSql.GetOutboundAttachment);
            Add(first, organizationId.Value);
            Add(first, jobId);

            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                return await reader.ReadAsync(ct).ConfigureAwait(false)
                    ? new OutboundAttachment(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetInt64(3))
                    : null;
            }
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<MediaReference>> ListMediaReferencesAsync(OrganizationId organizationId, Guid objectId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(MediaObjectSql.ListMediaReferences);
            Add(first, organizationId.Value);
            Add(first, objectId);

            List<MediaReference> rows = [];
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    rows.Add(new MediaReference(
                        reader.GetGuid(0),
                        await reader.GetFieldValueAsync<Guid[]>(1, ct).ConfigureAwait(false)));
                }
            }

            return rows;
        }
    }
    private static void Add(NpgsqlBatchCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);
}
