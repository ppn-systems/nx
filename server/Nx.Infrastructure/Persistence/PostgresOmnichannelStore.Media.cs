// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Domain.Storage;

namespace Nx.Infrastructure.Persistence;

public sealed partial class PostgresOmnichannelStore
{
    /// <inheritdoc />
    public async Task<StorageObjectRecord?> GetMediaObjectAsync(OrganizationId organizationId, Guid objectId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmnichannelSql.GetMediaObject, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, objectId);

            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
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

        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmnichannelSql.InsertOmniMediaObject, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, record.Id.Value);
            Add(cmd, record.ObjectKey);
            Add(cmd, record.OriginalFileName);
            Add(cmd, record.ContentType);
            Add(cmd, record.SizeBytes);
            Add(cmd, record.ImageWidth);
            Add(cmd, record.ImageHeight);
            Add(cmd, record.CreatedAt);
            _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<ContactAvatarState?> GetContactAvatarStateAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        string providerUserId,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(providerUserId);

        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmnichannelSql.GetContactAvatarState, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, channelAccountId);
            Add(cmd, providerUserId);

            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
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
            using NpgsqlCommand cmd = new(OmnichannelSql.SetContactAvatar, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, contactId);
            Add(cmd, objectId);
            Add(cmd, sourceHash);

            bool updated = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is not null;
            await session.CommitAsync(ct).ConfigureAwait(false);
            return updated;
        }
    }

    /// <inheritdoc />
    public async Task<OutboundAttachment?> GetOutboundAttachmentAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmnichannelSql.GetOutboundAttachment, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, jobId);

            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                return await reader.ReadAsync(ct).ConfigureAwait(false)
                    ? new OutboundAttachment(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetInt64(3))
                    : null;
            }
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OmniMediaReference>> ListMediaReferencesAsync(OrganizationId organizationId, Guid objectId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmnichannelSql.ListMediaReferences, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, objectId);

            List<OmniMediaReference> rows = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    rows.Add(new OmniMediaReference(
                        reader.GetGuid(0),
                        await reader.GetFieldValueAsync<Guid[]>(1, ct).ConfigureAwait(false)));
                }
            }

            return rows;
        }
    }
}
