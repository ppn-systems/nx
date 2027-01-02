// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Persistence.Storage;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Storage;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Storage;
using Nx.Infrastructure.Persistence.Chat;
using Nx.Infrastructure.Persistence.Chat.Messages;
using Nx.Infrastructure.Persistence.Identity.Audit;

namespace Nx.Infrastructure.Persistence.Storage;

/// <summary>
/// PostgreSQL implementation of <see cref="IFileDeletionStore"/>. Lock order: organization (shared), room row, messages, stored
/// object, as send and recall lock them after the room. Customer messages are locked in the order of conversation and number,
/// as the erasure of a contact locks them. A removal that does not end in <see cref="FileRemovalStatus.Removed"/> rolls back,
/// so the room's numbers have no holes.
/// </summary>
public sealed class PostgresFileDeletionStore : IFileDeletionStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresFileDeletionStore"/>.</summary>
    public PostgresFileDeletionStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<FileDeletionCandidate> InspectAsync(
        OrganizationId organizationId,
        Guid objectId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            Guid roomId = Guid.Empty;
            bool held = false;
            bool customer;
            using (NpgsqlCommand file = Command(db, FileDeletionSql.GetFile, organizationId.Value, objectId))
            {
                NpgsqlDataReader reader = await file.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (!await reader.ReadAsync(ct).ConfigureAwait(false)
                        || (StorageObjectStatus)reader.GetInt16(0) != StorageObjectStatus.Committed)
                    {
                        return Candidate(FileDeletionState.NotFound);
                    }

                    StorageObjectPurpose purpose = (StorageObjectPurpose)reader.GetInt16(1);
                    customer = reader.GetBoolean(3);
                    if (customer)
                    {
                        if (reader.GetBoolean(4)
                            || purpose is not (StorageObjectPurpose.ChatAttachment or StorageObjectPurpose.OmniMedia))
                        {
                            return Candidate(FileDeletionState.NotAllowed);
                        }
                    }
                    else if (purpose != StorageObjectPurpose.ChatAttachment
                        || await reader.IsDBNullAsync(2, ct).ConfigureAwait(false))
                    {
                        return Candidate(FileDeletionState.NotAllowed);
                    }
                    else
                    {
                        roomId = reader.GetGuid(2);
                        held = reader.GetBoolean(4);
                    }
                }
            }

            if (customer)
            {
                return await InspectCustomerFileAsync(db, organizationId, objectId, ct).ConfigureAwait(false);
            }

            List<FileHolder> holders = [];
            using (NpgsqlCommand list = Command(db, FileDeletionSql.ListHolders, organizationId.Value, objectId, nowUtc.UtcDateTime, roomId))
            {
                NpgsqlDataReader reader = await list.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        holders.Add(new FileHolder(reader.GetGuid(1), reader.GetBoolean(2)));
                    }
                }
            }

            // A file only a recalled, expired or cleared message holds is gone; one that nothing holds is not of a message.
            return holders.Count > 0
                ? new FileDeletionCandidate(FileDeletionState.Deletable, new RoomId(roomId), holders)
                : Candidate(held ? FileDeletionState.NotFound : FileDeletionState.NotAllowed);
        }
    }

    /// <inheritdoc />
    public async Task<FileRemovalResult> RemoveAsync(
        OrganizationId organizationId,
        FileRemoval removal,
        Func<Guid, Guid, long, AuditLogEntry> audit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(removal);
        ArgumentNullException.ThrowIfNull(audit);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            bool organizationHeld;
            using (NpgsqlCommand hold = Command(db, FileDeletionSql.LockOrganizationHold, organizationId.Value))
            {
                organizationHeld = await hold.ExecuteScalarAsync(ct).ConfigureAwait(false) is true;
            }

            (long seq, bool roomHeld)? allocated = await AllocateAsync(db, organizationId, removal.RoomId, ct).ConfigureAwait(false);
            if (allocated is not { } room)
            {
                return FileRemovalResult.Refused(FileRemovalStatus.NotFound);
            }

            List<(Guid Id, Guid SenderId)> holders = [];
            using (NpgsqlCommand list = Command(db, FileDeletionSql.LockHolders, organizationId.Value, removal.ObjectId, removal.NowUtc.UtcDateTime, removal.RoomId.Value))
            {
                NpgsqlDataReader reader = await list.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        holders.Add((reader.GetGuid(0), reader.GetGuid(1)));
                    }
                }
            }

            if (holders.Count == 0)
            {
                return FileRemovalResult.Refused(FileRemovalStatus.NotFound);
            }

            if (holders.Any(h => !removal.AllowedSenders.Contains(h.SenderId)))
            {
                return FileRemovalResult.Refused(FileRemovalStatus.NotAllowed);
            }

            if (organizationHeld || room.roomHeld)
            {
                return FileRemovalResult.Refused(FileRemovalStatus.UnderHold);
            }

            string objectKey;
            long sizeBytes;
            using (NpgsqlCommand retire = Command(db, FileDeletionSql.RetireObject, organizationId.Value, removal.ObjectId, removal.NowUtc.UtcDateTime))
            {
                NpgsqlDataReader reader = await retire.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        return FileRemovalResult.Refused(FileRemovalStatus.NotFound);
                    }

                    objectKey = reader.GetString(0);
                    sizeBytes = reader.GetInt64(1);
                }
            }

            List<FileRemovedMessage> changed = [];
            long seq = room.seq;
            for (int i = 0; i < holders.Count; i++)
            {
                if (i > 0)
                {
                    seq = (await AllocateAsync(db, organizationId, removal.RoomId, ct).ConfigureAwait(false))!.Value.Seq;
                }

                changed.Add(await RemoveOneAsync(db, organizationId, removal, holders[i].Id, seq, ct).ConfigureAwait(false));
                await AuditLogWriter
                    .InsertAuditLogAsync(db, organizationId, audit(holders[i].Id, holders[i].SenderId, sizeBytes), ct)
                    .ConfigureAwait(false);
            }

            // Not cancelled: a commit that is under way is waited for, so the answer says what happened.
            await db.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new FileRemovalResult(FileRemovalStatus.Removed, objectKey, changed);
        }
    }

    /// <inheritdoc />
    public async Task<CustomerFileRemovalResult> RemoveFromConversationsAsync(
        OrganizationId organizationId,
        CustomerFileRemoval removal,
        Func<CustomerFileHolder, long, AuditLogEntry> audit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(removal);
        ArgumentNullException.ThrowIfNull(audit);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            bool organizationHeld;
            using (NpgsqlCommand hold = Command(db, FileDeletionSql.LockOrganizationHold, organizationId.Value))
            {
                organizationHeld = await hold.ExecuteScalarAsync(ct).ConfigureAwait(false) is true;
            }

            List<CustomerFileHolder> holders = [];
            bool visible = false;
            bool pending = false;
            using (NpgsqlCommand list = Command(db, FileDeletionSql.LockCustomerHolders, organizationId.Value, removal.ObjectId))
            {
                NpgsqlDataReader reader = await list.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        Guid sender = await reader.IsDBNullAsync(2, ct).ConfigureAwait(false) ? Guid.Empty : reader.GetGuid(2);
                        holders.Add(new CustomerFileHolder(reader.GetGuid(0), reader.GetGuid(1), sender));
                        visible |= reader.GetBoolean(3);
                        pending |= (DeliveryState)reader.GetInt16(4) == DeliveryState.Pending;
                    }
                }
            }

            if (!visible)
            {
                return CustomerFileRemovalResult.Refused(FileRemovalStatus.NotFound);
            }

            // A recalled holder counts too: its sender's file goes with the object.
            if (holders.Any(h => h.SenderMemberId != Guid.Empty && !removal.AllowedSenders.Contains(h.SenderMemberId)))
            {
                return CustomerFileRemovalResult.Refused(FileRemovalStatus.NotAllowed);
            }

            if (organizationHeld)
            {
                return CustomerFileRemovalResult.Refused(FileRemovalStatus.UnderHold);
            }

            if (pending)
            {
                return CustomerFileRemovalResult.Refused(FileRemovalStatus.Pending);
            }

            // Waits for a send or a quick reply that is storing the file now; what they stored is seen below.
            string objectKey;
            long sizeBytes;
            using (NpgsqlCommand retire = Command(db, FileDeletionSql.RetireCustomerObject, organizationId.Value, removal.ObjectId, removal.NowUtc.UtcDateTime))
            {
                NpgsqlDataReader reader = await retire.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        return CustomerFileRemovalResult.Refused(FileRemovalStatus.NotFound);
                    }

                    objectKey = reader.GetString(0);
                    sizeBytes = reader.GetInt64(1);
                }
            }

            using (NpgsqlCommand quick = Command(db, FileDeletionSql.IsHeldByQuickReply, organizationId.Value, removal.ObjectId))
            {
                if (await quick.ExecuteScalarAsync(ct).ConfigureAwait(false) is true)
                {
                    return CustomerFileRemovalResult.Refused(FileRemovalStatus.NotAllowed);
                }
            }

            int marked = 0;
            using (NpgsqlCommand mark = Command(
                db, FileDeletionSql.RemoveCustomerMessageFiles, organizationId.Value, removal.ObjectId, removal.NowUtc.UtcDateTime, removal.ActorId.Value))
            {
                NpgsqlDataReader reader = await mark.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        marked++;
                    }
                }
            }

            if (marked > holders.Count)
            {
                return CustomerFileRemovalResult.Refused(FileRemovalStatus.Pending);
            }

            for (int i = 0; i < holders.Count; i++)
            {
                await AuditLogWriter.InsertAuditLogAsync(db, organizationId, audit(holders[i], sizeBytes), ct).ConfigureAwait(false);
            }

            // Not cancelled: a commit that is under way is waited for, so the answer says what happened.
            await db.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new CustomerFileRemovalResult(FileRemovalStatus.Removed, objectKey, holders);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> ListCopiesAsync(
        OrganizationId organizationId,
        IReadOnlyList<string> objectKeys,
        IReadOnlyList<Guid> excluded,
        int limit,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(objectKeys);
        ArgumentNullException.ThrowIfNull(excluded);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand command = Command(
                db, FileDeletionSql.ListCopies, organizationId.Value, objectKeys.ToArray(), excluded.ToArray(), nowUtc.UtcDateTime, limit);
            List<Guid> ids = [];
            NpgsqlDataReader reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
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
    public async Task<FileRemovalSum> SumFreedAsync(
        OrganizationId organizationId,
        IReadOnlyList<string> objectKeys,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(objectKeys);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand command = Command(db, FileDeletionSql.SumFreed, organizationId.Value, objectKeys.ToArray());
            NpgsqlDataReader reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                _ = await reader.ReadAsync(ct).ConfigureAwait(false);
                return new FileRemovalSum(reader.GetInt64(0), reader.GetBoolean(1));
            }
        }
    }

    // A quick reply keeps its file; a recalled message shows none, but its sender still has to be one the caller may act on.
    private static async Task<FileDeletionCandidate> InspectCustomerFileAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        Guid objectId,
        CancellationToken ct)
    {
        using (NpgsqlCommand quick = Command(db, FileDeletionSql.IsHeldByQuickReply, organizationId.Value, objectId))
        {
            if (await quick.ExecuteScalarAsync(ct).ConfigureAwait(false) is true)
            {
                return Candidate(FileDeletionState.NotAllowed);
            }
        }

        List<FileHolder> holders = [];
        bool visible = false;
        using (NpgsqlCommand list = Command(db, FileDeletionSql.ListCustomerHolders, organizationId.Value, objectId))
        {
            NpgsqlDataReader reader = await list.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    Guid sender = await reader.IsDBNullAsync(2, ct).ConfigureAwait(false) ? Guid.Empty : reader.GetGuid(2);
                    holders.Add(new FileHolder(sender, reader.GetBoolean(3)));
                    visible |= reader.GetBoolean(4);
                }
            }
        }

        return visible
            ? new FileDeletionCandidate(FileDeletionState.Deletable, default, holders)
            : Candidate(FileDeletionState.NotFound);
    }

    private static FileDeletionCandidate Candidate(FileDeletionState state) => new(state, default, []);

    private static NpgsqlCommand Command(OrganizationDbSession db, string sql, params ReadOnlySpan<object> values)
    {
        NpgsqlCommand command = new(sql, db.Connection, db.Transaction);
        foreach (object value in values)
        {
            _ = command.Parameters.AddWithValue(value);
        }

        return command;
    }

    private static async Task<(long Seq, bool RoomHeld)?> AllocateAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        RoomId roomId,
        CancellationToken ct)
    {
        using NpgsqlCommand command = Command(db, FileDeletionSql.AllocateSeqAndReadHold, organizationId.Value, roomId.Value);
        NpgsqlDataReader reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            return await reader.ReadAsync(ct).ConfigureAwait(false) ? (reader.GetInt64(0), reader.GetBoolean(1)) : null;
        }
    }

    private static async Task<FileRemovedMessage> RemoveOneAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        FileRemoval removal,
        Guid messageId,
        long modSeq,
        CancellationToken ct)
    {
        using NpgsqlBatch batch = new(db.Connection, db.Transaction);
        NpgsqlBatchCommand remove = new(FileDeletionSql.RemoveMessageFile);
        _ = remove.Parameters.AddWithValue(organizationId.Value);
        _ = remove.Parameters.AddWithValue(removal.RoomId.Value);
        _ = remove.Parameters.AddWithValue(messageId);
        _ = remove.Parameters.AddWithValue(removal.NowUtc.UtcDateTime);
        _ = remove.Parameters.AddWithValue(removal.ActorId.Value);
        _ = remove.Parameters.AddWithValue(modSeq);
        batch.BatchCommands.Add(remove);
        ChangedMessageReader.AddCommands(batch, organizationId, removal.RoomId, new MessageId(messageId));

        NpgsqlDataReader reader = await batch.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            _ = await reader.ReadAsync(ct).ConfigureAwait(false);
            MessageRecord row = await ChatDataReaderMapper.ReadMessageRowAsync(reader, ct).ConfigureAwait(false);
            (MessageRecord message, MessageHiddenMembers hiddenFrom) = await ChangedMessageReader.ReadAsync(reader, row, ct).ConfigureAwait(false);
            return new FileRemovedMessage(message, hiddenFrom);
        }
    }
}
