// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Shell.Services.Abstractions;
using Nx.Shell.Services.Contacts;
using Nx.Shell.Services.Omnichannel;
using Nx.Shell.Services.Session;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Conversations;
using Nx.Socket.Omnichannel.Messages;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Storage.Abstractions;

namespace Nx.Shell.Services.Timeline;

/// <summary>
/// Loads older history of a channel conversation: turns the reply and the later finish push into one
/// <see cref="ConversationHistoryPage"/>. It keeps only command ids and outcomes, never message text.
/// </summary>
internal sealed class ConversationHistorySessionService : IConversationHistoryClient
{
    /// <summary>How long the finish push is awaited before the fetch counts as failed.</summary>
    public static readonly TimeSpan FinishTimeout = TimeSpan.FromSeconds(60);

    /// <summary>The most finish pushes without a waiter that are remembered.</summary>
    public const int MaxBufferedFinishes = 16;

    private readonly IChannelMessageSocketClient _socket;
    private readonly ChannelRoomStore _rooms;
    private readonly MemberDirectoryService _memberDirectory;
    private readonly ILocalWorkspaceStore _store;
    private readonly LocalizationService _loc;
    private readonly IWorkspaceSessionState _state;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, TaskCompletionSource<ConversationHistoryFetchOutcome>> _waiters = [];
    private readonly Dictionary<Guid, Task<ConversationHistoryFetchOutcome>> _inFlight = [];
    private readonly List<KeyValuePair<Guid, ConversationHistoryFetchOutcome>> _buffer = [];

    public ConversationHistorySessionService(
        IChannelMessageSocketClient socket,
        ChannelRoomStore rooms,
        MemberDirectoryService memberDirectory,
        ILocalWorkspaceStore store,
        LocalizationService loc,
        IWorkspaceSessionState state,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(rooms);
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(loc);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(time);
        _socket = socket;
        _rooms = rooms;
        _memberDirectory = memberDirectory;
        _store = store;
        _loc = loc;
        _state = state;
        _time = time;
    }

    /// <inheritdoc />
    public async Task<ConversationHistoryPage> LoadOlderAsync(Guid roomId, long beforeRoomSeq, int limit, CancellationToken ct = default)
    {
        if (roomId == Guid.Empty
            || limit < 1
            || !_rooms.TryGet(roomId, out ConversationRoomItem? room)
            || room.ExternalChannel is null
            || room.IsOverseeReadOnly)
        {
            return Page(OpStatus.Invalid, ConversationHistoryLoadState.Unavailable, [], ConversationHistoryFetchOutcome.Failed);
        }

        ConversationHistoryOutcome outcome = await SocketCallGuard.OutcomeAsync(
            () => _socket.LoadOlderConversationHistoryAsync(roomId, beforeRoomSeq, limit, ct),
            new ConversationHistoryOutcome(OpStatus.Fault, ConversationHistoryLoadState.Unavailable, Guid.Empty, [])).ConfigureAwait(false);

        if (!outcome.IsOk)
        {
            return Page(outcome.Status, ConversationHistoryLoadState.Unavailable, [], ConversationHistoryFetchOutcome.Failed);
        }

        if (outcome.State == ConversationHistoryLoadState.Messages)
        {
            IReadOnlyList<ChatMessageItem> items = await this.MapAndStoreAsync(roomId, room, outcome.Messages, ct).ConfigureAwait(false);
            return Page(OpStatus.Ok, ConversationHistoryLoadState.Messages, items, ConversationHistoryFetchOutcome.Loaded);
        }

        if (outcome.State == ConversationHistoryLoadState.Fetching)
        {
            return new ConversationHistoryPage(OpStatus.Ok, ConversationHistoryLoadState.Fetching, [], this.TrackFetchAsync(roomId, outcome.CommandId));
        }

        return outcome.State == ConversationHistoryLoadState.Throttled
            ? Page(OpStatus.Ok, ConversationHistoryLoadState.Throttled, [], ConversationHistoryFetchOutcome.Throttled)
            : Page(OpStatus.Ok, ConversationHistoryLoadState.Unavailable, [], ConversationHistoryFetchOutcome.Failed);
    }

    /// <summary>Completes the waiter of a finished fetch, or remembers the push until its reply arrives.</summary>
    public void OnFinished(ConversationHistoryFetchFinishedSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        TaskCompletionSource<ConversationHistoryFetchOutcome>? waiter;
        lock (_gate)
        {
            if (!_waiters.Remove(snapshot.CommandId, out waiter))
            {
                _buffer.Add(new KeyValuePair<Guid, ConversationHistoryFetchOutcome>(snapshot.CommandId, snapshot.Outcome));
                if (_buffer.Count > MaxBufferedFinishes)
                {
                    _buffer.RemoveAt(0);
                }
            }
        }

        _ = waiter?.TrySetResult(snapshot.Outcome);
    }

    private static ConversationHistoryPage Page(
        OpStatus status,
        ConversationHistoryLoadState state,
        IReadOnlyList<ChatMessageItem> messages,
        ConversationHistoryFetchOutcome finished)
        => new(status, state, messages, Task.FromResult(finished));

    private Task<ConversationHistoryFetchOutcome> TrackFetchAsync(Guid roomId, Guid commandId)
    {
        lock (_gate)
        {
            if (commandId == Guid.Empty)
            {
                // Another member's fetch: no finish push will ever reach us, unless our own is still running.
                return _inFlight.TryGetValue(roomId, out Task<ConversationHistoryFetchOutcome>? running)
                    ? running
                    : Task.FromResult(ConversationHistoryFetchOutcome.Throttled);
            }

            TaskCompletionSource<ConversationHistoryFetchOutcome> tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            int buffered = _buffer.FindIndex(e => e.Key == commandId);
            if (buffered >= 0)
            {
                _ = tcs.TrySetResult(_buffer[buffered].Value);
                _buffer.RemoveAt(buffered);
            }
            else
            {
                _waiters[commandId] = tcs;
            }

            Task<ConversationHistoryFetchOutcome> task = this.WaitAsync(roomId, commandId, tcs);

            // A finish push that overtook the reply completes the wait synchronously: nothing is in flight then.
            if (!task.IsCompleted)
            {
                _inFlight[roomId] = task;
            }

            return task;
        }
    }

    private async Task<ConversationHistoryFetchOutcome> WaitAsync(Guid roomId, Guid commandId, TaskCompletionSource<ConversationHistoryFetchOutcome> tcs)
    {
        using CancellationTokenSource timerCts = new();
        _ = await Task.WhenAny(tcs.Task, Task.Delay(FinishTimeout, _time, timerCts.Token)).ConfigureAwait(false);
        await timerCts.CancelAsync().ConfigureAwait(false);

        lock (_gate)
        {
            _ = _waiters.Remove(commandId);
            _ = _inFlight.Remove(roomId);
        }

        return tcs.Task.IsCompletedSuccessfully ? await tcs.Task.ConfigureAwait(false) : ConversationHistoryFetchOutcome.Failed;
    }

    private async Task<IReadOnlyList<ChatMessageItem>> MapAndStoreAsync(
        Guid roomId,
        ConversationRoomItem room,
        IReadOnlyList<ChannelMessageSnapshot> snapshots,
        CancellationToken ct)
    {
        if (snapshots.Count == 0)
        {
            return [];
        }

        List<Guid> senderIds = new(snapshots.Count);
        for (int i = 0; i < snapshots.Count; i++)
        {
            senderIds.Add(snapshots[i].SenderMemberId);
        }

        IReadOnlyDictionary<Guid, string> names = await _memberDirectory.GetMemberNamesAsync(senderIds, ct).ConfigureAwait(false);
        List<ChatMessageItem> items = new(snapshots.Count);
        for (int i = 0; i < snapshots.Count; i++)
        {
            items.Add(OmnichannelModelMapper.MapMessage(snapshots[i], room, _state.Account.MemberId, _state.Account.DisplayName, names, _loc));
        }

        items.Sort(static (a, b) => a.RoomSeq.CompareTo(b.RoomSeq));
        List<StoredMessage> stored = new(items.Count);
        for (int i = 0; i < items.Count; i++)
        {
            stored.Add(new StoredMessage(items[i], 0));
        }

        await _store.UpsertMessagesAsync(roomId, stored, ct).ConfigureAwait(false);
        return items;
    }
}
