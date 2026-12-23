// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Nx.UI.Core.Models;

namespace Nx.UI.Storage.LocalStore;

/// <content>Room members and conversation labels.</content>
public sealed partial class SqliteLocalWorkspaceStore
{
    /// <inheritdoc />
    public Task<IReadOnlyList<ConversationMemberItem>> LoadMembersAsync(Guid roomId, CancellationToken ct = default)
    {
        return _queue.RunAsync<IReadOnlyList<ConversationMemberItem>>(async workerCt =>
        {
            List<ConversationMemberItem> result = [];
            using SqliteCommand cmd = this.Command("SELECT payload FROM members WHERE room_id = $room ORDER BY ordinal");
            _ = cmd.Parameters.AddWithValue("$room", Id(roomId));
            using SqliteDataReader reader = await cmd.ExecuteReaderAsync(workerCt).ConfigureAwait(false);
            while (await reader.ReadAsync(workerCt).ConfigureAwait(false))
            {
                ConversationMemberItem? member = JsonSerializer.Deserialize(reader.GetString(0), LocalStoreJsonContext.Default.ConversationMemberItem);
                if (member is not null)
                {
                    result.Add(member);
                }
            }

            return result;
        }, ct);
    }

    /// <inheritdoc />
    public Task ReplaceMembersAsync(Guid roomId, IReadOnlyList<ConversationMemberItem> members, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(members);
        return _queue.RunAsync(async workerCt =>
        {
            SqliteTransaction tx = await this.BeginAsync(workerCt).ConfigureAwait(false);
            await using ConfiguredAsyncDisposable txScope = tx.ConfigureAwait(false);
            List<ConversationMemberItem> unique = LastOccurrenceWins.Collapse(members, static m => m.MemberId);
            HashSet<string> keep = new(StringComparer.Ordinal);
            foreach (ConversationMemberItem item in unique)
            {
                _ = keep.Add(Id(item.MemberId));
            }

            List<string> existing = [];
            using (SqliteCommand list = this.Command("SELECT member_id FROM members WHERE room_id = $room", tx))
            {
                _ = list.Parameters.AddWithValue("$room", Id(roomId));
                using SqliteDataReader reader = await list.ExecuteReaderAsync(workerCt).ConfigureAwait(false);
                while (await reader.ReadAsync(workerCt).ConfigureAwait(false))
                {
                    existing.Add(reader.GetString(0));
                }
            }

            using (SqliteCommand delete = this.Command("DELETE FROM members WHERE room_id = $room AND member_id = $member", tx))
            {
                SqliteParameter deleteRoom = delete.Parameters.Add("$room", SqliteType.Text);
                SqliteParameter deleteMember = delete.Parameters.Add("$member", SqliteType.Text);
                deleteRoom.Value = Id(roomId);
                foreach (string memberId in existing)
                {
                    if (!keep.Contains(memberId))
                    {
                        deleteMember.Value = memberId;
                        _ = await delete.ExecuteNonQueryAsync(workerCt).ConfigureAwait(false);
                    }
                }
            }

            using SqliteCommand insert = this.Command(
                "INSERT INTO members(room_id, member_id, ordinal, payload) VALUES($room, $member, $ordinal, $payload) " +
                "ON CONFLICT(room_id, member_id) DO UPDATE SET ordinal = excluded.ordinal, payload = excluded.payload " +
                "WHERE members.ordinal <> excluded.ordinal OR members.payload <> excluded.payload",
                tx);
            SqliteParameter room = insert.Parameters.Add("$room", SqliteType.Text);
            SqliteParameter member = insert.Parameters.Add("$member", SqliteType.Text);
            SqliteParameter ordinal = insert.Parameters.Add("$ordinal", SqliteType.Integer);
            SqliteParameter payload = insert.Parameters.Add("$payload", SqliteType.Text);
            room.Value = Id(roomId);
            for (int i = 0; i < unique.Count; i++)
            {
                ConversationMemberItem item = unique[i];
                member.Value = Id(item.MemberId);
                ordinal.Value = i;
                payload.Value = JsonSerializer.Serialize(item with { AvatarBytes = null }, LocalStoreJsonContext.Default.ConversationMemberItem);
                _ = await insert.ExecuteNonQueryAsync(workerCt).ConfigureAwait(false);
            }

            using (SqliteCommand erased = this.Command(
                "UPDATE members SET payload = json_set(payload, '$.DisplayName', '') " +
                "WHERE room_id = $room AND member_id IN (SELECT member_id FROM member_names WHERE is_erased = 1)",
                tx))
            {
                _ = erased.Parameters.AddWithValue("$room", Id(roomId));
                _ = await erased.ExecuteNonQueryAsync(workerCt).ConfigureAwait(false);
            }

            await tx.CommitAsync(workerCt).ConfigureAwait(false);
        }, ct);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ConversationLabelItem>> LoadLabelsAsync(CancellationToken ct = default)
    {
        return _queue.RunAsync<IReadOnlyList<ConversationLabelItem>>(async workerCt =>
        {
            List<ConversationLabelItem> result = [];
            using SqliteCommand cmd = this.Command("SELECT payload FROM labels ORDER BY ordinal");
            using SqliteDataReader reader = await cmd.ExecuteReaderAsync(workerCt).ConfigureAwait(false);
            while (await reader.ReadAsync(workerCt).ConfigureAwait(false))
            {
                ConversationLabelItem? label = JsonSerializer.Deserialize(reader.GetString(0), LocalStoreJsonContext.Default.ConversationLabelItem);
                if (label is not null)
                {
                    result.Add(label);
                }
            }

            return result;
        }, ct);
    }

    /// <inheritdoc />
    public Task ReplaceLabelsAsync(IReadOnlyList<ConversationLabelItem> labels, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(labels);
        return _queue.RunAsync(async workerCt =>
        {
            SqliteTransaction tx = await this.BeginAsync(workerCt).ConfigureAwait(false);
            await using ConfiguredAsyncDisposable txScope = tx.ConfigureAwait(false);
            List<ConversationLabelItem> unique = LastOccurrenceWins.Collapse(labels, static l => l.LabelId);
            HashSet<string> keep = new(StringComparer.Ordinal);
            foreach (ConversationLabelItem item in unique)
            {
                _ = keep.Add(Id(item.LabelId));
            }

            List<string> existing = [];
            using (SqliteCommand list = this.Command("SELECT label_id FROM labels", tx))
            using (SqliteDataReader reader = await list.ExecuteReaderAsync(workerCt).ConfigureAwait(false))
            {
                while (await reader.ReadAsync(workerCt).ConfigureAwait(false))
                {
                    existing.Add(reader.GetString(0));
                }
            }

            using (SqliteCommand delete = this.Command("DELETE FROM labels WHERE label_id = $label", tx))
            {
                SqliteParameter deleteLabel = delete.Parameters.Add("$label", SqliteType.Text);
                foreach (string labelId in existing)
                {
                    if (!keep.Contains(labelId))
                    {
                        deleteLabel.Value = labelId;
                        _ = await delete.ExecuteNonQueryAsync(workerCt).ConfigureAwait(false);
                    }
                }
            }

            using SqliteCommand insert = this.Command(
                "INSERT INTO labels(label_id, ordinal, payload) VALUES($label, $ordinal, $payload) " +
                "ON CONFLICT(label_id) DO UPDATE SET ordinal = excluded.ordinal, payload = excluded.payload " +
                "WHERE labels.ordinal <> excluded.ordinal OR labels.payload <> excluded.payload",
                tx);
            SqliteParameter label = insert.Parameters.Add("$label", SqliteType.Text);
            SqliteParameter ordinal = insert.Parameters.Add("$ordinal", SqliteType.Integer);
            SqliteParameter payload = insert.Parameters.Add("$payload", SqliteType.Text);
            for (int i = 0; i < unique.Count; i++)
            {
                ConversationLabelItem item = unique[i];
                label.Value = Id(item.LabelId);
                ordinal.Value = i;
                payload.Value = JsonSerializer.Serialize(item, LocalStoreJsonContext.Default.ConversationLabelItem);
                _ = await insert.ExecuteNonQueryAsync(workerCt).ConfigureAwait(false);
            }

            await tx.CommitAsync(workerCt).ConfigureAwait(false);
        }, ct);
    }
}
