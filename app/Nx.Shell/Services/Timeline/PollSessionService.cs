// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Shell.Services.Session;
using Nx.Socket.Chat.Abstractions;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Chat.Polls;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Core.Text;
using Nx.Shell.Services.Abstractions;

namespace Nx.Shell.Services.Timeline;

/// <summary>Creates, votes and closes polls, and keeps the states that arrive in the local copy of their messages.</summary>
internal sealed class PollSessionService : IDisposable
{
    // The server's bound of one request.
    private const int MaxIdsPerRead = 50;

    private readonly IPollSocketClient _socket;
    private readonly ILocalWorkspaceStore _store;
    private readonly LocalizationService _loc;
    private readonly IWorkspaceSessionState _state;
    private readonly Action<ChatMessageItem> _messageReceived;
    private readonly Action<Guid, Guid, PollItem> _pollChanged;
    private readonly IDisposable _subscription;

    public PollSessionService(
        IPollSocketClient socket,
        ILocalWorkspaceStore store,
        LocalizationService loc,
        IWorkspaceSessionState state,
        Action<ChatMessageItem> messageReceived,
        Action<Guid, Guid, PollItem> pollChanged)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(loc);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(messageReceived);
        ArgumentNullException.ThrowIfNull(pollChanged);
        _socket = socket;
        _store = store;
        _loc = loc;
        _state = state;
        _messageReceived = messageReceived;
        _pollChanged = pollChanged;
        _subscription = socket.SubscribePollChanges(push => _ = this.ApplyAsync(push.RoomId, push.MessageId, push.Poll));
    }

    public void Dispose() => _subscription.Dispose();

    public async Task<OpStatus> CreateAsync(Guid roomId, Guid clientMessageId, NewPoll poll, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(poll);
        (OpStatus status, ChatMessageSnapshot? message) = await SocketCallGuard
            .RefusableAsync(
                () => _socket.CreatePollAsync(
                    roomId,
                    clientMessageId,
                    poll.Question,
                    [.. poll.Options],
                    poll.Multiple,
                    poll.Anonymous,
                    poll.ClosesAtUtc?.ToUnixTimeMilliseconds() ?? 0,
                    ct),
                static refused => (refused, (ChatMessageSnapshot?)null))
            .ConfigureAwait(false);
        if (status == OpStatus.Ok && message is not null)
        {
            StoredMessage stored = WorkspaceModelMapper.MapStoredMessage(message, _state.Account.MemberId, _state.Account.DisplayName, _loc);
            await this.KeepAsync(() => _store.UpsertMessagesAsync(roomId, [stored], ct)).ConfigureAwait(false);
            _messageReceived(stored.Message);
        }

        return status;
    }

    public async Task<OpStatus> VoteAsync(Guid roomId, Guid messageId, int optionMask, CancellationToken ct)
    {
        (OpStatus status, ChatPollSnapshot? poll) = await SocketCallGuard
            .RefusableAsync(
                () => _socket.VoteAsync(roomId, messageId, optionMask, ct),
                static refused => (refused, (ChatPollSnapshot?)null))
            .ConfigureAwait(false);
        if (status == OpStatus.Ok && poll is not null)
        {
            await this.ApplyAsync(roomId, messageId, poll).ConfigureAwait(false);
        }

        return status;
    }

    public Task<OpStatus> CloseAsync(Guid roomId, Guid messageId, CancellationToken ct)
        => SocketCallGuard.RefusableAsync(() => _socket.CloseAsync(roomId, messageId, ct), static status => status);

    public async Task RefreshAsync(Guid roomId, IReadOnlyList<Guid> messageIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(messageIds);
        foreach (Guid[] ids in messageIds.Chunk(MaxIdsPerRead))
        {
            (OpStatus status, IReadOnlyList<(Guid MessageId, ChatPollSnapshot Poll)> polls) = await SocketCallGuard
                .RefusableAsync(
                    () => _socket.GetPollsAsync(roomId, ids, ct),
                    static refused => (refused, (IReadOnlyList<(Guid, ChatPollSnapshot)>)[]))
                .ConfigureAwait(false);
            if (status != OpStatus.Ok)
            {
                return;
            }

            foreach ((Guid messageId, ChatPollSnapshot poll) in polls)
            {
                await this.ApplyAsync(roomId, messageId, poll).ConfigureAwait(false);
            }
        }
    }

    public async Task<(OpStatus Status, IReadOnlyList<PollVoterItem> Voters, bool HasMore)> ListVotersAsync(
        Guid roomId,
        Guid messageId,
        int optionIndex,
        Guid afterMemberId,
        CancellationToken ct)
    {
        (OpStatus status, IReadOnlyList<ChatPollVoterSnapshot> voters, bool hasMore) = await SocketCallGuard
            .RefusableAsync(
                () => _socket.ListVotersAsync(roomId, messageId, optionIndex, afterMemberId, ct: ct),
                static refused => (refused, (IReadOnlyList<ChatPollVoterSnapshot>)[], false))
            .ConfigureAwait(false);
        return (status, [.. voters.Select(v => new PollVoterItem(v.MemberId, v.Erased ? RoomPreviewText.SenderName(v.MemberId, true, _loc) : v.DisplayName))], hasMore);
    }

    private async Task ApplyAsync(Guid roomId, Guid messageId, ChatPollSnapshot snapshot)
    {
        PollItem poll = WorkspaceModelMapper.MapPoll(snapshot);
        await this.KeepAsync(() => _store.UpdatePollAsync(roomId, messageId, poll, CancellationToken.None)).ConfigureAwait(false);
        _pollChanged(roomId, messageId, poll);
    }

    // The local copy is best effort: a failed write never fails what the server already did.
    private async Task KeepAsync(Func<Task> write)
    {
        try
        {
            await write().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            // The next read of the room brings the state again.
        }
    }
}
