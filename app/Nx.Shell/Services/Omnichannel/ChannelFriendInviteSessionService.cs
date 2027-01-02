// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Shell.Services.Session;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Contacts;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Storage.Abstractions;

namespace Nx.Shell.Services.Omnichannel;

/// <summary>
/// Sends an agent's answer to a received friend request once, and puts each new state of a card into the stored
/// message. It moves no cursor, raises no message and does nothing by itself.
/// </summary>
internal sealed class ChannelFriendInviteSessionService : IChannelFriendInviteWorkspaceSession
{
    private readonly IChannelFriendSocketClient _socket;
    private readonly ILocalWorkspaceStore _store;
    private readonly Func<bool?> _canAnswer;

    // Done when the state that arrived last has been raised.
    private Task _lastTurn = Task.CompletedTask;

    public ChannelFriendInviteSessionService(IChannelFriendSocketClient socket, ILocalWorkspaceStore store, Func<bool?> canAnswer)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(canAnswer);
        _socket = socket;
        _store = store;
        _canAnswer = canAnswer;
    }

    public event Action<Guid, Guid, ChannelFriendInviteItem>? ChannelFriendInviteChanged;

    public bool? CanAnswerChannelFriendInvites => _canAnswer();

    public async Task<ChannelFriendInviteReply> AnswerChannelFriendInviteAsync(Guid roomId, Guid messageId, ChannelFriendInviteAnswer answer, CancellationToken ct = default)
    {
        AnswerChannelFriendInviteOutcome outcome = await SocketCallGuard.OutcomeAsync(
            () => SocketCallGuard.RefusableAsync(
                () => _socket.AnswerChannelFriendInviteAsync(roomId, messageId, answer, ct),
                static refused => new AnswerChannelFriendInviteOutcome(refused, ChannelFriendRequestRefusal.None, null)),
            new AnswerChannelFriendInviteOutcome(OpStatus.Fault, ChannelFriendRequestRefusal.None, null)).ConfigureAwait(false);

        ChannelFriendInviteItem? invite = outcome.Invite is null ? null : Map(outcome.Invite);
        if (invite is not null)
        {
            await this.ApplyAsync(roomId, messageId, invite).ConfigureAwait(false);
        }

        return new ChannelFriendInviteReply(outcome.Status, outcome.Refusal, invite);
    }

    public void OnChanged(ChannelFriendInviteChangedSnapshot push)
    {
        ArgumentNullException.ThrowIfNull(push);
        _ = this.ApplyAsync(push.ConversationId, push.MessageId, Map(push.Invite));
    }

    internal static ChannelFriendInviteItem Map(ChannelFriendInviteSnapshot invite) => new(
        invite.State,
        invite.Note,
        DateTimeOffset.FromUnixTimeMilliseconds(invite.RequestedAtUnixMs),
        invite.ClosedAtUnixMs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(invite.ClosedAtUnixMs) : null);

    // Writes can end in any order as far as their callers see, so each state is raised only after the one that arrived
    // before it. The write still comes first: a room read after the card changed finds the same state.
    private async Task ApplyAsync(Guid roomId, Guid messageId, ChannelFriendInviteItem invite)
    {
        TaskCompletionSource turn = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task before = Interlocked.Exchange(ref _lastTurn, turn.Task);
        Task kept = this.KeepAsync(roomId, messageId, invite);
        try
        {
            await before.ConfigureAwait(false);
            await kept.ConfigureAwait(false);
            this.ChannelFriendInviteChanged?.Invoke(roomId, messageId, invite);
        }
        finally
        {
            turn.SetResult();
        }
    }

    private async Task KeepAsync(Guid roomId, Guid messageId, ChannelFriendInviteItem invite)
    {
        try
        {
            await _store.UpdateFriendInviteAsync(roomId, messageId, invite).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The cache is best-effort; the card on screen still follows.
        }
    }
}
