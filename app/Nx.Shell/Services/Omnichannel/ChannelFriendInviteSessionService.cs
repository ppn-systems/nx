// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Logging;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Shell.Services.Session;
using Nx.Socket.Abstractions;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

namespace Nx.Shell.Services.Omnichannel;

/// <summary>
/// Sends an agent's answer to a received friend request once, and puts each new state of a card into the stored
/// message. It moves no cursor, raises no message and does nothing by itself.
/// </summary>
internal sealed class ChannelFriendInviteSessionService
{
    private readonly IChannelFriendSocketClient _socket;
    private readonly ILocalWorkspaceStore _store;
    private readonly Action<Guid, Guid, ChannelFriendInviteItem> _changed;

    public ChannelFriendInviteSessionService(IChannelFriendSocketClient socket, ILocalWorkspaceStore store, Action<Guid, Guid, ChannelFriendInviteItem> changed)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(changed);
        _socket = socket;
        _store = store;
        _changed = changed;
    }

    public async Task<ChannelFriendInviteReply> AnswerAsync(Guid roomId, Guid messageId, ChannelFriendInviteAnswer answer, CancellationToken ct)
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

    private async Task ApplyAsync(Guid roomId, Guid messageId, ChannelFriendInviteItem invite)
    {
        try
        {
            await _store.UpdateFriendInviteAsync(roomId, messageId, invite).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The cache is best-effort; the card on screen still follows. Ids and the kind of failure only.
            Logger.TryGet(LogEventLevel.Warning, "LocalStore")?.Log(
                this, "The card of a friend request was not stored for {Room} {Message}: {Failure}", roomId, messageId, ex.GetType().Name);
        }

        _changed(roomId, messageId, invite);
    }
}
