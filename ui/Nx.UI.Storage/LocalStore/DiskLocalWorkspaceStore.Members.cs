// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Rooms;
using Nx.UI.Storage.LocalStore.Database;

namespace Nx.UI.Storage.LocalStore;

/// <content>Room members and conversation labels.</content>
public sealed partial class DiskLocalWorkspaceStore
{
    /// <inheritdoc />
    public Task<IReadOnlyList<ConversationMemberItem>> LoadMembersAsync(Guid roomId, CancellationToken ct = default)
        => _queue.RunAsync(workerCt => Task.FromResult<IReadOnlyList<ConversationMemberItem>>(this.Read(s =>
            s.Table<Guid, MemberListRow>().TryFindByKey(roomId, out MemberListRow row) ? Parse(row) : [])), ct);

    /// <inheritdoc />
    public Task ReplaceMembersAsync(Guid roomId, IReadOnlyList<ConversationMemberItem> members, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(members);
        return _queue.RunAsync(workerCt =>
        {
            this.Write(w =>
            {
                List<ConversationMemberItem> next = [.. LastOccurrenceWins.Collapse(members, static m => m.MemberId).Select(m =>
                    w.Table<MemberNameRow>().TryFindByKey(m.MemberId, out MemberNameRow name) && name.Erased
                        ? m with { AvatarBytes = null, DisplayName = string.Empty }
                        : m with { AvatarBytes = null })];
                bool held = w.Table<MemberListRow>().TryFindByKey(roomId, out MemberListRow row);
                if (held)
                {
                    HashSet<Guid> stays = [.. next.Select(static m => m.MemberId)];
                    if (Parse(row).Exists(m => !stays.Contains(m.MemberId)))
                    {
                        w.NoteRemoval();
                    }
                }

                if (next.Count == 0)
                {
                    _ = w.Delete<MemberListRow>(roomId);
                    return;
                }

                byte[] payload = Payload(next);
                if (!held || !payload.AsSpan().SequenceEqual(row.Payload))
                {
                    w.Put(new MemberListRow { Id = roomId, Payload = payload });
                }
            });
            return Task.CompletedTask;
        }, ct);
    }

    private static List<ConversationMemberItem> Parse(in MemberListRow row)
        => JsonSerializer.Deserialize(row.Payload, LocalStoreJsonContext.Default.ListConversationMemberItem) ?? [];

    private static byte[] Payload(List<ConversationMemberItem> members)
        => JsonSerializer.SerializeToUtf8Bytes(members, LocalStoreJsonContext.Default.ListConversationMemberItem);

    /// <inheritdoc />
    public Task<IReadOnlyList<ConversationLabelItem>> LoadLabelsAsync(CancellationToken ct = default)
        => _queue.RunAsync(workerCt => Task.FromResult<IReadOnlyList<ConversationLabelItem>>(this.Read(s =>
        {
            List<(int Ordinal, ConversationLabelItem Label)> read = [];
            foreach (LabelRow row in s.Scan<LabelRow>())
            {
                if (JsonSerializer.Deserialize(row.Payload, LocalStoreJsonContext.Default.ConversationLabelItem) is { } label)
                {
                    read.Add((row.Ordinal, label));
                }
            }

            return read.OrderBy(static l => l.Ordinal).Select(static l => l.Label).ToList();
        })), ct);

    /// <inheritdoc />
    public Task ReplaceLabelsAsync(IReadOnlyList<ConversationLabelItem> labels, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(labels);
        return _queue.RunAsync(workerCt =>
        {
            this.Write(w =>
            {
                List<ConversationLabelItem> unique = LastOccurrenceWins.Collapse(labels, static l => l.LabelId);
                HashSet<Guid> keep = [.. unique.Select(static l => l.LabelId)];
                List<Guid> gone = [];
                foreach (LabelRow row in w.Table<LabelRow>().Scan())
                {
                    if (!keep.Contains(row.Id))
                    {
                        gone.Add(row.Id);
                    }
                }

                foreach (Guid id in gone)
                {
                    _ = w.Delete<LabelRow>(id);
                }

                for (int i = 0; i < unique.Count; i++)
                {
                    byte[] payload = JsonSerializer.SerializeToUtf8Bytes(unique[i], LocalStoreJsonContext.Default.ConversationLabelItem);
                    if (!w.Table<LabelRow>().TryFindByKey(unique[i].LabelId, out LabelRow held)
                        || held.Ordinal != i || !payload.AsSpan().SequenceEqual(held.Payload))
                    {
                        w.Put(new LabelRow { Id = unique[i].LabelId, Ordinal = i, Payload = payload });
                    }
                }
            });
            return Task.CompletedTask;
        }, ct);
    }
}
