// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Abstractions.Persistence.Chat.Contacts;
using Nx.Contracts.Common;
using Nx.Domain.Chat;
using Nx.Domain.Chat.Contacts;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Persistence.Chat.Contacts;

/// <summary>
/// PostgreSQL implementation of <see cref="IConversationLabelStore"/>.
/// </summary>
public sealed class PostgresConversationLabelStore : IConversationLabelStore
{
    private readonly NpgsqlDataSource _dataSource;
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a new <see cref="PostgresConversationLabelStore"/>.</summary>
    public PostgresConversationLabelStore(NpgsqlDataSource dataSource, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ConversationLabelRecord>> ListMemberLabelsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            return await ReadMemberLabelsAsync(session, organizationId, memberId, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, ConversationLabelRecord? Label)> UpsertMemberLabelAsync(
        ConversationLabelRecord label,
        bool isCreate,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(label);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, label.OrganizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            try
            {
                if (isCreate)
                {
                    using (NpgsqlCommand countCmd = new(ConversationLabelSql.CountMemberConversationLabels, session.Connection, session.Transaction))
                    {
                        _ = countCmd.Parameters.AddWithValue(label.OrganizationId.Value);
                        _ = countCmd.Parameters.AddWithValue(label.MemberId.Value);
                        object? scalar = await countCmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
                        int existingCount = scalar is int count ? count : 0;
                        if (existingCount >= ChatDomainPolicy.MaxLabelsPerMember)
                        {
                            return (OpStatus.Conflict, null);
                        }
                    }

                    using NpgsqlCommand insertCmd = new(ConversationLabelSql.InsertConversationLabel, session.Connection, session.Transaction);
                    _ = insertCmd.Parameters.AddWithValue(label.OrganizationId.Value);
                    _ = insertCmd.Parameters.AddWithValue(label.MemberId.Value);
                    _ = insertCmd.Parameters.AddWithValue(label.Id.Value);
                    _ = insertCmd.Parameters.AddWithValue(label.Name);
                    _ = insertCmd.Parameters.AddWithValue((short)label.ColorIndex);
                    _ = insertCmd.Parameters.AddWithValue(label.SortOrder);
                    _ = insertCmd.Parameters.AddWithValue(label.UpdatedAt);
                    _ = await insertCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
                else
                {
                    using NpgsqlCommand updateCmd = new(ConversationLabelSql.UpdateConversationLabel, session.Connection, session.Transaction);
                    _ = updateCmd.Parameters.AddWithValue(label.OrganizationId.Value);
                    _ = updateCmd.Parameters.AddWithValue(label.MemberId.Value);
                    _ = updateCmd.Parameters.AddWithValue(label.Id.Value);
                    _ = updateCmd.Parameters.AddWithValue(label.Name);
                    _ = updateCmd.Parameters.AddWithValue((short)label.ColorIndex);
                    _ = updateCmd.Parameters.AddWithValue(label.SortOrder);
                    _ = updateCmd.Parameters.AddWithValue(label.UpdatedAt);
                    int affected = await updateCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    if (affected == 0)
                    {
                        return (OpStatus.NotFound, null);
                    }

                    using NpgsqlCommand clearRoomsCmd = new(ConversationLabelSql.DeleteConversationLabelRooms, session.Connection, session.Transaction);
                    _ = clearRoomsCmd.Parameters.AddWithValue(label.OrganizationId.Value);
                    _ = clearRoomsCmd.Parameters.AddWithValue(label.MemberId.Value);
                    _ = clearRoomsCmd.Parameters.AddWithValue(label.Id.Value);
                    _ = await clearRoomsCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                if (label.RoomIds.Count > 0)
                {
                    Guid[] rawRoomIds = new Guid[label.RoomIds.Count];
                    for (int i = 0; i < label.RoomIds.Count; i++)
                    {
                        rawRoomIds[i] = label.RoomIds[i].Value;
                    }

                    using NpgsqlCommand insertRoomsCmd = new(ConversationLabelSql.InsertConversationLabelRooms, session.Connection, session.Transaction);
                    _ = insertRoomsCmd.Parameters.AddWithValue(label.OrganizationId.Value);
                    _ = insertRoomsCmd.Parameters.AddWithValue(label.MemberId.Value);
                    _ = insertRoomsCmd.Parameters.AddWithValue(label.Id.Value);
                    _ = insertRoomsCmd.Parameters.Add(new NpgsqlParameter
                    {
                        Value = rawRoomIds,
                        NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid,
                    });
                    _ = insertRoomsCmd.Parameters.AddWithValue(label.UpdatedAt);
                    _ = await insertRoomsCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                IReadOnlyList<ConversationLabelRecord> all = await ReadMemberLabelsAsync(
                    session,
                    label.OrganizationId,
                    label.MemberId,
                    ct).ConfigureAwait(false);
                await session.CommitAsync(ct).ConfigureAwait(false);

                ConversationLabelRecord? saved = null;
                for (int i = 0; i < all.Count; i++)
                {
                    if (all[i].Id == label.Id)
                    {
                        saved = all[i];
                        break;
                    }
                }

                return saved is null ? (OpStatus.NotFound, null) : (OpStatus.Ok, saved);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                return (OpStatus.Conflict, null);
            }
        }
    }

    /// <inheritdoc />
    public async Task<OpStatus> DeleteMemberLabelAsync(
        OrganizationId organizationId,
        MemberId memberId,
        LabelId labelId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(ConversationLabelSql.DeleteConversationLabel);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(memberId.Value);
            _ = first.Parameters.AddWithValue(labelId.Value);
            int affected = await session.ExecuteFirstNonQueryAsync(ct).ConfigureAwait(false);
            if (affected == 0)
            {
                return OpStatus.NotFound;
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return OpStatus.Ok;
        }
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetRoomMemberLabelsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        RoomId roomId,
        IReadOnlyList<LabelId> labelIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(labelIds);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            {
                NpgsqlBatchCommand first = session.CreateFirstCommand(ConversationLabelSql.FindLabelableRoomMember);
                _ = first.Parameters.AddWithValue(organizationId.Value);
                _ = first.Parameters.AddWithValue(roomId.Value);
                _ = first.Parameters.AddWithValue(memberId.Value);

                NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        return OpStatus.NotFound;
                    }
                }
            }

            using (NpgsqlCommand deleteCmd = new(ConversationLabelSql.DeleteRoomConversationLabels, session.Connection, session.Transaction))
            {
                _ = deleteCmd.Parameters.AddWithValue(organizationId.Value);
                _ = deleteCmd.Parameters.AddWithValue(memberId.Value);
                _ = deleteCmd.Parameters.AddWithValue(roomId.Value);
                _ = await deleteCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            if (labelIds.Count > 0)
            {
                Guid[] rawLabelIds = new Guid[labelIds.Count];
                for (int i = 0; i < labelIds.Count; i++)
                {
                    rawLabelIds[i] = labelIds[i].Value;
                }

                using NpgsqlCommand insertCmd = new(ConversationLabelSql.InsertRoomConversationLabels, session.Connection, session.Transaction);
                _ = insertCmd.Parameters.AddWithValue(organizationId.Value);
                _ = insertCmd.Parameters.AddWithValue(memberId.Value);
                _ = insertCmd.Parameters.AddWithValue(roomId.Value);
                _ = insertCmd.Parameters.Add(new NpgsqlParameter
                {
                    Value = rawLabelIds,
                    NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid,
                });
                _ = insertCmd.Parameters.AddWithValue(_timeProvider.GetUtcNow());
                _ = await insertCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return OpStatus.Ok;
        }
    }

    private static async Task<IReadOnlyList<ConversationLabelRecord>> ReadMemberLabelsAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct)
    {
        Dictionary<Guid, List<RoomId>> roomsByLabel = [];
        using (NpgsqlCommand roomsCmd = new(ConversationLabelSql.ListMemberLabelRooms, session.Connection, session.Transaction))
        {
            _ = roomsCmd.Parameters.AddWithValue(organizationId.Value);
            _ = roomsCmd.Parameters.AddWithValue(memberId.Value);

            NpgsqlDataReader reader = await roomsCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    Guid labelGuid = reader.GetGuid(0);
                    RoomId roomId = new(reader.GetGuid(1));
                    if (!roomsByLabel.TryGetValue(labelGuid, out List<RoomId>? list))
                    {
                        list = [];
                        roomsByLabel[labelGuid] = list;
                    }

                    list.Add(roomId);
                }
            }
        }

        List<ConversationLabelRecord> labels = [];
        using (NpgsqlCommand labelsCmd = new(ConversationLabelSql.ListMemberConversationLabels, session.Connection, session.Transaction))
        {
            _ = labelsCmd.Parameters.AddWithValue(organizationId.Value);
            _ = labelsCmd.Parameters.AddWithValue(memberId.Value);

            NpgsqlDataReader reader = await labelsCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    Guid id = reader.GetGuid(2);
                    IReadOnlyList<RoomId> roomIds = roomsByLabel.TryGetValue(id, out List<RoomId>? list)
                        ? list
                        : [];

                    labels.Add(new ConversationLabelRecord
                    {
                        OrganizationId = new OrganizationId(reader.GetGuid(0)),
                        MemberId = new MemberId(reader.GetGuid(1)),
                        Id = new LabelId(id),
                        Name = reader.GetString(3),
                        ColorIndex = (byte)Math.Clamp((int)reader.GetInt16(4), 0, ChatDomainPolicy.MaxLabelColorIndex),
                        SortOrder = reader.GetInt32(5),
                        UpdatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(6, ct).ConfigureAwait(false),
                        RoomIds = roomIds,
                    });
                }
            }
        }

        return labels;
    }
}
