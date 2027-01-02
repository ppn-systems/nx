// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;

namespace Nx.UI.Tests.Fixtures.FakeWorkspace;

public sealed partial class FakeWorkspaceSession
{
    private FakeRoomPreferences? _roomPreferencesCalls;

    /// <inheritdoc />
    public IRoomPreferenceWorkspaceSession RoomPreferences => this.Preferences;

    private FakeRoomPreferences Preferences => _roomPreferencesCalls ??= new FakeRoomPreferences(this);

    private sealed class FakeRoomPreferences(FakeWorkspaceSession session) : IRoomPreferenceWorkspaceSession
    {
        /// <inheritdoc />
        /// <remarks>Raised only by <see cref="ChangeRoomElsewhere"/>: the fake has a single local writer.</remarks>
        public event Action<IReadOnlyList<ConversationRoomItem>>? RoomPreferencesChanged;

        /// <inheritdoc />
        /// <remarks>Never raised: the fake has a single local writer.</remarks>
        public event Action<Guid, bool>? RoomRemoved
        {
            add { }
            remove { }
        }

        /// <inheritdoc />
        public event Action<Guid, long, int>? RoomReadStateUpdated;

        public void RaisePreferencesChanged(ConversationRoomItem room) => this.RoomPreferencesChanged?.Invoke([room]);

        public void RaiseReadState(Guid roomId, long lastReadSeq) => this.RoomReadStateUpdated?.Invoke(roomId, lastReadSeq, 0);

        /// <inheritdoc />
        public Task<OpStatus> LeaveRoomAsync(Guid roomId, CancellationToken ct = default)
        {
            _ = ct;
            return Task.FromResult(session._rooms.Remove(roomId) ? OpStatus.Ok : OpStatus.NotFound);
        }

        /// <inheritdoc />
        public Task<OpStatus> SetRoomNotifyLevelAsync(Guid roomId, NotifyLevel level, CancellationToken ct = default)
            => throw new NotSupportedException();

        /// <inheritdoc />
        public Task<OpStatus> ClearRoomHistoryAsync(Guid roomId, long upToRoomSeq, CancellationToken ct = default)
        {
            _ = ct;
            if (!session._messages.TryGetValue(roomId, out List<ChatMessageItem>? list))
            {
                return Task.FromResult(OpStatus.NotFound);
            }

            _ = list.RemoveAll(m => m.RoomSeq <= upToRoomSeq);
            if (session._rooms.TryGetValue(roomId, out ConversationRoomItem? room))
            {
                session._rooms[roomId] = room with
                {
                    LastMessagePreview = string.Empty,
                    LastMessageSenderPrefix = string.Empty,
                    UnreadCount = 0,
                    MentionCount = 0,
                };
            }

            return Task.FromResult(OpStatus.Ok);
        }

        /// <inheritdoc />
        public Task<OpStatus> ClearRoomHistoryForEveryoneAsync(Guid roomId, long upToRoomSeq, CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
