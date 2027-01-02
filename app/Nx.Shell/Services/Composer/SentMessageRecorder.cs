// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Shell.Services.Abstractions;
using Nx.Shell.Services.Omnichannel;
using Nx.Socket.Omnichannel.Messages;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Storage.Abstractions;

namespace Nx.Shell.Services.Composer;

/// <summary>What follows the server's answer to a send, the same for a text and a file.</summary>
internal sealed class SentMessageRecorder(ChannelRoomStore channelRooms, ILocalWorkspaceStore store, IWorkspaceSessionState state)
{
    /// <summary>
    /// Takes the answer to a reply or a note in a customer conversation: marks the row and the room, and keeps a row the
    /// server took. <paramref name="deadline"/> is the reply deadline the room showed before the send, and
    /// <paramref name="quoteSent"/> says whether a quote went with it.
    /// </summary>
    public async Task<ChatMessageItem> ApplyChannelAnswerAsync(
        ChatMessageItem sent,
        SendChannelMessageOutcome outcome,
        DateTimeOffset? deadline,
        bool quoteSent,
        CancellationToken ct)
    {
        // The server has queued a reply, and only its change says the platform took it. A note never leaves Nx.
        sent = sent with
        {
            IsAwaitingPlatform = outcome.IsOk && !sent.IsInternalNote,
            IsRefusedAsLate = outcome.ReplyWindowClosed,
            IsRefusalTransient = !outcome.IsOk && !outcome.ReplyWindowClosed && SendRefusal.IsTransient(outcome.Status),
            // The server answers Invalid for a message it cannot quote, one without the platform's ids yet included.
            FailureReason = quoteSent && outcome.Status == OpStatus.Invalid
                ? MessageFailureReason.QuoteRefused
                : MessageFailureReason.None,
        };

        if (!sent.IsInternalNote && outcome.Status == OpStatus.Unavailable)
        {
            // The server refused because the account cannot send.
            await channelRooms.MarkSendUnavailableAsync(sent.RoomId, ct).ConfigureAwait(false);
        }

        if (outcome.ReplyWindowClosed)
        {
            await channelRooms.MarkReplyRefusedAsLateAsync(sent.RoomId, deadline, ct).ConfigureAwait(false);
        }

        if (outcome.IsOk)
        {
            await this.CacheAsync(sent, ct).ConfigureAwait(false);
        }

        return sent;
    }

    /// <summary>Writes a sent row to the local cache.</summary>
    public async Task CacheAsync(ChatMessageItem sent, CancellationToken ct)
    {
        try
        {
            if (!channelRooms.Contains(sent.RoomId))
            {
                sent = sent with { QuoteReply = StoredQuote.Neutral(sent.QuoteReply, state.QuoteAuthorFallback) };
            }

            // ModSeq 0: the next delta sync replaces this row; highest_mod_seq is untouched. The reply names no end, so a
            // disappearing message gets its end from that sync.
            await store.UpsertMessagesAsync(sent.RoomId, [new StoredMessage(sent, 0)], ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The cache is best-effort; a failed write never fails the send.
        }
    }
}
