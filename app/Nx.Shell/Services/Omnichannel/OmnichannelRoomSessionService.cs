// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Shell.Services.Abstractions;
using Nx.Shell.Services.Contacts;
using Nx.Shell.Services.Conversations;
using Nx.Shell.Services.Rooms;
using Nx.Socket.Abstractions;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

namespace Nx.Shell.Services.Omnichannel;

/// <summary>Syncs omnichannel conversations and their messages, marks them read and sets their assignees.</summary>
internal sealed class OmnichannelRoomSessionService(
    IConversationSocketClient conversations,
    IChannelMessageSocketClient channelMessages,
    ILocalWorkspaceStore store,
    ChannelRoomStore channelRooms,
    ChannelAccountRegistry channelAccounts,
    MemberDirectoryService memberDirectory,
    LocalizationService loc,
    IWorkspaceSessionState state)
{
    private const int ConversationSyncLimit = 200;
    private const int MaxPages = 5;

    /// <summary>Replaces the in-memory conversations with the synced ones and appends them to <paramref name="rooms"/>.</summary>
    public async Task AppendRoomsAsync(List<ConversationRoomItem> rooms, CancellationToken ct)
    {
        try
        {
            SyncConversationsOutcome outcome = await conversations
                .SyncConversationsAsync(ConversationSyncLimit, ct)
                .ConfigureAwait(false);

            if (outcome.Status == OpStatus.Forbidden)
            {
                channelRooms.Clear();
                return;
            }

            if (outcome.IsOk)
            {
                List<Guid> assigneeIds = [];
                for (int i = 0; i < outcome.Conversations.Count; i++)
                {
                    assigneeIds.AddRange(outcome.Conversations[i].AssigneeMemberIds);
                }

                IReadOnlyDictionary<Guid, string> names = await memberDirectory.GetMemberNamesAsync(assigneeIds, ct).ConfigureAwait(false);
                await channelAccounts.RefreshAsync(ct).ConfigureAwait(false);
                Dictionary<Guid, ConversationRoomItem> known = [];
                foreach (KeyValuePair<Guid, ConversationRoomItem> previous in channelRooms.Entries)
                {
                    known[previous.Key] = previous.Value;
                }

                channelRooms.Clear();
                for (int i = 0; i < outcome.Conversations.Count; i++)
                {
                    ConversationRoomItem room = OmnichannelModelMapper.MapConversation(outcome.Conversations[i], names, loc, channelAccounts.IsSendUnavailable(outcome.Conversations[i].ChannelAccountId));
                    if (known.TryGetValue(room.RoomId, out ConversationRoomItem? before))
                    {
                        room = room with
                        {
                            CustomerHandle = before.CustomerHandle,
                            IsReplyRefusedAsLate = before.IsReplyRefusedAsLate && room.ReplyDeadlineUtc == before.ReplyDeadlineUtc,
                        };
                    }

                    channelRooms[room.RoomId] = room;
                    rooms.Add(room);
                }

                return;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Fall through to the cached omnichannel rooms.
        }

        await this.AppendCachedRoomsAsync(rooms, ct).ConfigureAwait(false);
    }

    /// <summary>Pages the conversation forward from the newest cached sequence into the local cache.</summary>
    public async Task<IReadOnlyList<ChatMessageItem>> LoadMessagesAsync(Guid roomId, CancellationToken ct)
    {
        try
        {
            long? highestCached = await store.GetHighestRoomSeqAsync(roomId, ct).ConfigureAwait(false);
            ConversationRoomItem room = channelRooms[roomId];
            long afterSeq = ConversationSyncCursor.Start(highestCached, room.LastSeq, RoomSyncSessionService.CachedMessageLimit);

            for (int page = 0; page < MaxPages; page++)
            {
                SyncConversationOutcome outcome = await channelMessages
                    .SyncConversationAsync(roomId, afterSeq, RoomSyncSessionService.CachedMessageLimit, ct)
                    .ConfigureAwait(false);
                if (!outcome.IsOk)
                {
                    break;
                }

                if (outcome.Messages.Count > 0)
                {
                    List<Guid> senderIds = [];
                    for (int i = 0; i < outcome.Messages.Count; i++)
                    {
                        senderIds.Add(outcome.Messages[i].SenderMemberId);
                    }

                    IReadOnlyDictionary<Guid, string> names = await memberDirectory.GetMemberNamesAsync(senderIds, ct).ConfigureAwait(false);
                    List<StoredMessage> stored = new(outcome.Messages.Count);
                    for (int i = 0; i < outcome.Messages.Count; i++)
                    {
                        ChatMessageItem item = OmnichannelModelMapper.MapMessage(
                            outcome.Messages[i], room, state.Account.MemberId, state.Account.DisplayName, names, loc);
                        stored.Add(new StoredMessage(item, 0, 0));
                        afterSeq = ConversationSyncCursor.Advance(afterSeq, item.RoomSeq);
                    }

                    await store.UpsertMessagesAsync(roomId, stored, ct).ConfigureAwait(false);
                }

                if (!ConversationSyncCursor.HasNextPage(outcome.HasMore, outcome.Messages.Count))
                {
                    break;
                }
            }

            return await store.LoadMessagesAsync(roomId, RoomSyncSessionService.CachedMessageLimit, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return await store.LoadMessagesAsync(roomId, RoomSyncSessionService.CachedMessageLimit, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Marks a conversation read on the server and, on success, in the in-memory room.</summary>
    public async Task MarkReadAsync(Guid roomId, long upToSeq, CancellationToken ct)
    {
        OpStatus status = await conversations.MarkConversationReadAsync(roomId, upToSeq, ct).ConfigureAwait(false);
        if (status == OpStatus.Ok)
        {
            await channelRooms.UpdateAsync(roomId, r => r with { LastReadSeq = upToSeq, UnreadCount = 0 }, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Replaces the assignees of a conversation; returns the resolved ids and a display summary.</summary>
    public async Task<(OpStatus Status, IReadOnlyList<Guid> AssigneeIds, string AssigneeSummary)> SetAssigneesAsync(
        Guid roomId,
        IReadOnlyList<Guid> assigneeMemberIds,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(assigneeMemberIds);

        IReadOnlyDictionary<Guid, string> names = await memberDirectory.GetMemberNamesAsync(assigneeMemberIds, ct).ConfigureAwait(false);
        List<Guid> requestedIds = [];
        List<Guid> resolvedIds = [];
        List<string> resolvedNames = [];
        HashSet<Guid> seen = [];

        for (int i = 0; i < assigneeMemberIds.Count; i++)
        {
            Guid memberId = assigneeMemberIds[i];
            if (memberId == Guid.Empty || !seen.Add(memberId))
            {
                continue;
            }

            requestedIds.Add(memberId);
            if (names.TryGetValue(memberId, out string? name))
            {
                resolvedIds.Add(memberId);
                resolvedNames.Add(name);
            }
        }

        OpStatus status = await conversations
            .SetConversationAssigneesAsync(roomId, requestedIds, ct)
            .ConfigureAwait(false);
        if (status != OpStatus.Ok)
        {
            return (status, [], string.Empty);
        }

        string summary = string.Join(", ", resolvedNames);
        await channelRooms.UpdateAsync(
            roomId,
            r => r with { AssigneeMemberIds = resolvedIds, AssigneeName = summary },
            ct).ConfigureAwait(false);
        return (OpStatus.Ok, resolvedIds, summary);
    }

    private async Task AppendCachedRoomsAsync(List<ConversationRoomItem> rooms, CancellationToken ct)
    {
        IReadOnlyList<ConversationRoomItem> cached = await store.LoadRoomsAsync(ct).ConfigureAwait(false);
        for (int i = 0; i < cached.Count; i++)
        {
            if (cached[i].Section == WorkspaceSection.Omnichannel)
            {
                channelRooms[cached[i].RoomId] = cached[i];
                rooms.Add(cached[i]);
            }
        }
    }
}
