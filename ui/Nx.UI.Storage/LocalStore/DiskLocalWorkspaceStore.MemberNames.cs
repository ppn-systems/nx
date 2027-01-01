// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Rooms;
using Nx.UI.Storage.LocalStore.Database;

namespace Nx.UI.Storage.LocalStore;

/// <content>Member names.</content>
public sealed partial class DiskLocalWorkspaceStore
{
    /// <inheritdoc />
    public Task<IReadOnlyList<MemberNameEntry>> LoadMemberNamesAsync(CancellationToken ct = default)
        => _queue.RunAsync(workerCt => Task.FromResult<IReadOnlyList<MemberNameEntry>>(this.Read(s =>
        {
            List<MemberNameEntry> result = [];
            foreach (MemberNameRow row in s.Scan<MemberNameRow>())
            {
                result.Add(new MemberNameEntry(row.Id, row.Name, row.Erased));
            }

            return result;
        })), ct);

    /// <inheritdoc />
    public Task SaveMemberNamesAsync(IReadOnlyList<MemberNameEntry> names, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(names);
        return _queue.RunAsync(workerCt =>
        {
            this.Write(w =>
            {
                HashSet<Guid> erased = [];
                bool newlyErased = false;
                foreach (MemberNameEntry entry in names)
                {
                    bool held = w.Table<MemberNameRow>().TryFindByKey(entry.MemberId, out MemberNameRow row);
                    if (held && row.Erased && !entry.IsErased)
                    {
                        continue;
                    }

                    if (!held || row.Erased != entry.IsErased || !string.Equals(row.Name, entry.DisplayName, StringComparison.Ordinal))
                    {
                        w.Put(new MemberNameRow { Id = entry.MemberId, Name = entry.DisplayName, Erased = entry.IsErased });
                    }

                    if (entry.IsErased)
                    {
                        _ = erased.Add(entry.MemberId);
                        newlyErased |= !held || !row.Erased;
                    }
                }

                if (erased.Count > 0 && (this.ScrubNames(w, erased) || newlyErased))
                {
                    w.NoteErasure();
                }
            });
            return Task.CompletedTask;
        }, ct);
    }

    // Every other stored place that holds a member's name, in the transaction that records the erasure.
    private bool ScrubNames(StoreWrite w, HashSet<Guid> erased)
    {
        List<MemberListRow> members = [];
        foreach (MemberListRow row in w.Table<MemberListRow>().Scan())
        {
            List<ConversationMemberItem> list = Parse(row);
            if (list.Exists(m => erased.Contains(m.MemberId) && m.DisplayName.Length > 0))
            {
                members.Add(new MemberListRow
                {
                    Id = row.Id,
                    Payload = Payload([.. list.Select(m => erased.Contains(m.MemberId) ? m with { DisplayName = string.Empty } : m)]),
                });
            }
        }

        // Only a row whose bytes name one of them is parsed: this walks every stored message.
        byte[][] ids = [.. erased.Select(static id => Encoding.UTF8.GetBytes(id.ToString("D")))];
        List<MessageRow> messages = [];
        foreach (MessageRow row in w.Table<MessageRow>().Scan())
        {
            if (Array.Exists(ids, id => row.Payload.AsSpan().IndexOf(id) >= 0)
                && Parse(row) is { SenderName.Length: > 0 } message && erased.Contains(message.SenderId))
            {
                MessageRow scrubbed = row;
                scrubbed.Payload = Payload(message with { SenderName = string.Empty });
                messages.Add(scrubbed);
            }
        }

        List<RoomRow> rooms = [];
        foreach (RoomRow row in w.Table<RoomRow>().Scan())
        {
            if (this.Parse(row) is not { } room)
            {
                continue;
            }

            ConversationRoomItem next = room;
            if (room.AssigneeName is { Length: > 0 } && room.AssigneeMemberIds.Any(erased.Contains))
            {
                next = next with { AssigneeName = string.Empty };
            }

            if (room.Title.Length > 0 && erased.Contains(room.PeerMemberId))
            {
                next = next with { Title = string.Empty };
            }

            if (!ReferenceEquals(next, room))
            {
                rooms.Add(new RoomRow
                {
                    Id = row.Id,
                    Payload = JsonSerializer.SerializeToUtf8Bytes(next, LocalStoreJsonContext.Default.ConversationRoomItem),
                });
            }
        }

        foreach (MemberListRow row in members)
        {
            w.Put(in row);
        }

        foreach (MessageRow row in messages)
        {
            w.Put(in row);
        }

        foreach (RoomRow row in rooms)
        {
            w.Put(in row);
        }

        return members.Count + messages.Count + rooms.Count > 0;
    }
}
