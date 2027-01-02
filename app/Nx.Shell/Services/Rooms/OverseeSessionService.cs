// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Shell.Services.Abstractions;
using Nx.Shell.Services.Session;
using Nx.Socket.Chat.Abstractions;
using Nx.Socket.Chat.Oversee;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.Text;
using Nx.UI.Core.Workspace;

namespace Nx.Shell.Services.Rooms;

/// <summary>
/// Read-only audited oversee reads. Rooms and messages live in memory only: nothing here touches the local store, so an
/// auditor's device never accumulates other people's private conversations.
/// </summary>
internal sealed class OverseeSessionService : IOverseeWorkspaceSession
{
    private const int DefaultPageLimit = 200;

    private readonly IOverseeSocketClient _socket;
    private readonly IWorkspaceSessionState _state;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly Func<IReadOnlyList<ChatMessageItem>, bool, CancellationToken, Task<IReadOnlyList<ChatMessageItem>>> _named;
    private readonly Lock _lock = new();
    private readonly Dictionary<Guid, List<ChatMessageItem>> _messages = [];
    private readonly ConcurrentDictionary<Guid, bool> _failedLoads = new();

    // When the listing was opened and how many rooms it has given, so that a later page sorts after the earlier ones.
    private DateTimeOffset _listedAt;
    private int _listed;

    // How often the listing was closed: an answer asked for before a close is not kept.
    private int _closings;

    public OverseeSessionService(
        IOverseeSocketClient socket,
        IWorkspaceSessionState state,
        LocalizationService loc,
        TimeProvider time,
        Func<IReadOnlyList<ChatMessageItem>, bool, CancellationToken, Task<IReadOnlyList<ChatMessageItem>>> named)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(loc);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(named);
        _named = named;
        _socket = socket;
        _state = state;
        _loc = loc;
        _time = time;
    }

    /// <summary>Returns true when <paramref name="roomId"/> was listed through oversee and must never use the member sync path.</summary>
    public bool Contains(Guid roomId)
    {
        lock (_lock)
        {
            return _messages.ContainsKey(roomId);
        }
    }

    /// <summary>Whether the latest message load of the room was refused or failed.</summary>
    public bool LastLoadFailed(Guid roomId) => _failedLoads.GetValueOrDefault(roomId);

    /// <summary>Forgets the listed rooms and every message read of them.</summary>
    public void Close()
    {
        lock (_lock)
        {
            _closings++;
            _messages.Clear();
            _failedLoads.Clear();
        }
    }

    /// <summary>Lists reviewable rooms (audited) and remembers their ids so later loads are routed here.</summary>
    public Task<(OpStatus Status, bool HasMore, IReadOnlyList<ConversationRoomItem> Rooms)> ListRoomsAsync(
        Guid afterRoomId,
        int limit = 50,
        CancellationToken ct = default)
        => SocketCallGuard.RefusableAsync(
            () => this.ListAsync(afterRoomId, limit, ct),
            static status => (status, false, (IReadOnlyList<ConversationRoomItem>)[]));

    private async Task<(OpStatus Status, bool HasMore, IReadOnlyList<ConversationRoomItem> Rooms)> ListAsync(
        Guid afterRoomId,
        int limit,
        CancellationToken ct)
    {
        int asked = this.Closings();
        OverseeRoomsOutcome outcome = await _socket.ListOverseeRoomsAsync(afterRoomId, limit, ct).ConfigureAwait(false);
        if (!outcome.IsOk)
        {
            return (outcome.Status, false, []);
        }

        List<ConversationRoomItem> rooms = new(outcome.Rooms.Count);
        lock (_lock)
        {
            // Closed meanwhile: nobody wants this page, and nothing of it is remembered.
            if (asked != _closings)
            {
                return (OpStatus.Ok, false, []);
            }

            if (afterRoomId == Guid.Empty)
            {
                _listedAt = _time.GetUtcNow();
                _listed = 0;
            }

            foreach (OverseeRoomSnapshot room in outcome.Rooms)
            {
                _ = _messages.TryAdd(room.RoomId, []);
                rooms.Add(new ConversationRoomItem
                {
                    RoomId = room.RoomId,
                    Section = WorkspaceSection.InternalChat,
                    Kind = room.Kind == RoomKind.PrivateChannel ? ConversationKind.PrivateChannel : ConversationKind.PublicChannel,
                    Title = room.Name,
                    Topic = room.Topic,
                    AvatarColorIndex = AvatarPalette.FromId(room.RoomId),
                    IsOverseeReadOnly = true,
                    IsDeleted = room.IsDeleted,
                    LastSeq = room.LastSeq,
                    LastReadSeq = room.LastSeq,
                    MemberCount = room.MemberCount,
                    LastActivityAtUtc = _listedAt.AddTicks(-_listed++),
                });
            }
        }

        return (OpStatus.Ok, outcome.HasMore, rooms);
    }

    public async Task<(OpStatus Status, bool HasMore, IReadOnlyList<ChatMessageItem> Messages)> ReadHistoryAsync(
        Guid roomId,
        long beforeRoomSeq,
        int limit = 50,
        CancellationToken ct = default)
    {
        (OpStatus status, bool hasMore, IReadOnlyList<ChatMessageItem> messages) = await this.ReadAsync(roomId, beforeRoomSeq, limit, ct).ConfigureAwait(false);
        return (status, hasMore, await _named(messages, true, ct).ConfigureAwait(false));
    }

    // Reads one audited page and merges it into the in-memory copy; a non-Ok status leaves memory untouched.
    private async Task<(OpStatus Status, bool HasMore, IReadOnlyList<ChatMessageItem> Messages)> ReadAsync(
        Guid roomId,
        long beforeRoomSeq,
        int limit,
        CancellationToken ct)
    {
        int asked = this.Closings();
        OverseeHistoryOutcome outcome = await _socket
            .ReadOverseeRoomHistoryAsync(roomId, beforeRoomSeq, limit <= 0 ? DefaultPageLimit : limit, ct)
            .ConfigureAwait(false);
        if (!outcome.IsOk)
        {
            return (outcome.Status, false, []);
        }

        ServerAccountDescriptor account = _state.Account;
        List<ChatMessageItem> page = [.. outcome.Messages.Select(m => WorkspaceModelMapper.MapMessage(m, account.MemberId, account.DisplayName, _loc))];
        lock (_lock)
        {
            if (asked != _closings)
            {
                return (OpStatus.Stale, false, []);
            }

            if (!_messages.TryGetValue(roomId, out List<ChatMessageItem>? known))
            {
                known = [];
                _messages[roomId] = known;
            }

            _ = known.RemoveAll(m => page.Exists(p => p.RoomSeq == m.RoomSeq));
            known.AddRange(page);
            known.Sort(static (a, b) => a.RoomSeq.CompareTo(b.RoomSeq));
            return (OpStatus.Ok, outcome.HasMore, [.. known]);
        }
    }

    /// <summary>Loads the newest page for an oversee room (one audited read); failures yield an empty list.</summary>
    public async Task<IReadOnlyList<ChatMessageItem>> LoadMessagesAsync(Guid roomId, CancellationToken ct)
    {
        (OpStatus status, _, IReadOnlyList<ChatMessageItem> messages) = await this.ReadAsync(roomId, 0, DefaultPageLimit, ct).ConfigureAwait(false);
        _failedLoads[roomId] = status != OpStatus.Ok;
        return status == OpStatus.Ok ? messages : [];
    }

    private int Closings()
    {
        lock (_lock)
        {
            return _closings;
        }
    }
}
