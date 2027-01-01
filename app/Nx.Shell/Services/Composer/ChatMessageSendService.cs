// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Shell.Services.Abstractions;
using Nx.Shell.Services.Omnichannel;
using Nx.Socket.Chat.Abstractions;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Connection;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Messages;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Workspace.Composer;

namespace Nx.Shell.Services.Composer;

/// <summary>Sends internal chat and omnichannel messages and writes the sent row to the local cache.</summary>
internal sealed class ChatMessageSendService(
    IChatMessageSocketClient messages,
    IChannelMessageSocketClient channelMessages,
    ILocalWorkspaceStore store,
    TimeProvider time,
    IWorkspaceSessionState state,
    ChannelRoomStore channelRooms)
{
    /// <summary>Sends a message to an internal room.</summary>
    public async Task<ChatMessageItem> SendInternalAsync(
        Guid roomId,
        Guid clientMessageId,
        string body,
        QuoteReplyPreview? quoteReply,
        bool isInternalNote,
        IReadOnlyList<Guid> mentionIds,
        bool mentionAll,
        CancellationToken ct)
    {
        if (isInternalNote)
        {
            throw new NotSupportedException("Omnichannel internal notes are not supported over the internal chat socket session.");
        }
        ArgumentNullException.ThrowIfNull(mentionIds);
        Guid[] mentions = mentionIds.Count == 0 ? [] : [.. mentionIds];

        SendMessageOutcome outcome;
        try
        {
            outcome = await messages.SendMessageAsync(
                roomId,
                clientMessageId,
                body,
                quoteReply?.TargetMessageId,
                mentions,
                mentionAll: mentionAll,
                ct: ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (RequestRejectionMapper.TryMap(ex, out OpStatus rejection))
        {
            ChatMessageItem refusal = this.BuildSent(roomId, clientMessageId, body, quoteReply, false, false, Guid.Empty, 0, 0, mentions, mentionAll);
            return refusal with { IsRefusalTransient = SendRefusal.IsTransient(rejection) };
        }

        ChatMessageItem sent = this.BuildSent(
            roomId, clientMessageId, body, quoteReply, false, outcome.IsOk, outcome.MessageId, outcome.RoomSeq,
            outcome.CreatedAtUnixMs, mentions, mentionAll);
        sent = sent with { IsRefusalTransient = !outcome.IsOk && SendRefusal.IsTransient(outcome.Status) };
        if (outcome.IsOk)
        {
            await this.CacheSentAsync(roomId, sent, ct).ConfigureAwait(false);
        }

        return sent;
    }

    /// <summary>Sends a message or an internal note to an omnichannel conversation.</summary>
    public async Task<ChatMessageItem> SendChannelAsync(
        Guid roomId,
        Guid clientMessageId,
        string body,
        QuoteReplyPreview? quoteReply,
        bool isInternalNote,
        IReadOnlyList<ChannelMentionWire> mentions,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(mentions);

        // A note has no quote on the wire, so its row shows none: it would be gone after a restart.
        if (isInternalNote)
        {
            quoteReply = null;
        }

        // Refused before any socket call: the server would answer Invalid (too many, note or quote with mentions).
        if (mentions.Count > ComposerLimits.MaxChannelMentions
            || (mentions.Count > 0 && (isInternalNote || quoteReply is not null)))
        {
            return this.BuildSent(roomId, clientMessageId, body, quoteReply, isInternalNote, false, Guid.Empty, 0, 0, [], false);
        }

        DateTimeOffset? deadline = channelRooms.ReplyDeadlineOf(roomId);
        SendChannelMessageOutcome outcome;
        try
        {
            outcome = isInternalNote
                ? await channelMessages.AddInternalNoteAsync(roomId, clientMessageId, body, ct).ConfigureAwait(false)
                : await channelMessages.SendChannelMessageAsync(roomId, clientMessageId, body, null, mentions, quoteReply?.TargetMessageId, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (RequestRejectionMapper.TryMap(ex, out OpStatus rejection))
        {
            ChatMessageItem refusal = this.BuildSent(roomId, clientMessageId, body, quoteReply, isInternalNote, false, Guid.Empty, 0, 0, [], false);
            return refusal with { IsRefusalTransient = SendRefusal.IsTransient(rejection) };
        }

        ChatMessageItem sent = this.BuildSent(
            roomId, clientMessageId, body, quoteReply, isInternalNote, outcome.IsOk, outcome.MessageId, outcome.Seq,
            outcome.CreatedAtUnixMs, [], false);
        // The server has queued a reply, and only its change says the platform took it. A note never leaves Nx.
        sent = sent with
        {
            IsAwaitingPlatform = outcome.IsOk && !isInternalNote,
            IsRefusedAsLate = outcome.ReplyWindowClosed,
            IsRefusalTransient = !outcome.IsOk && !outcome.ReplyWindowClosed && SendRefusal.IsTransient(outcome.Status),
            // The server answers Invalid for a message it cannot quote, one without the platform's ids yet included.
            FailureReason = !isInternalNote && quoteReply is not null && outcome.Status == OpStatus.Invalid
                ? MessageFailureReason.QuoteRefused
                : MessageFailureReason.None,
        };

        if (!isInternalNote && outcome.Status == OpStatus.Unavailable)
        {
            // The server refused because the account cannot send; remember it so the composer shows the same state.
            await channelRooms.UpdateAsync(roomId, r => r with { IsExternalSendUnavailable = true }, ct).ConfigureAwait(false);
            if (channelRooms.TryGet(roomId, out ConversationRoomItem? unavailableRoom))
            {
                channelRooms.RaiseRoomChanged(unavailableRoom);
            }
        }

        if (outcome.ReplyWindowClosed)
        {
            await channelRooms.MarkReplyRefusedAsLateAsync(roomId, deadline, ct).ConfigureAwait(false);
        }

        if (outcome.IsOk)
        {
            await this.CacheSentAsync(roomId, sent, ct).ConfigureAwait(false);
        }

        return sent;
    }

    private ChatMessageItem BuildSent(
        Guid roomId,
        Guid clientMessageId,
        string body,
        QuoteReplyPreview? quoteReply,
        bool isInternalNote,
        bool ok,
        Guid serverMessageId,
        long seq,
        long createdAtUnixMs,
        Guid[] mentions,
        bool mentionAll)
        => new()
        {
            MessageId = ok ? serverMessageId : clientMessageId,
            RoomId = roomId,
            RoomSeq = seq,
            ClientMessageId = clientMessageId,
            SenderId = state.Account.MemberId,
            SenderName = state.Account.DisplayName,
            SenderColorIndex = channelRooms.Contains(roomId) ? 0 : AvatarPalette.FromId(state.Account.MemberId),
            IsMine = true,
            IsInternalNote = isInternalNote,
            Body = body,
            MentionedMemberIds = mentions,
            MentionAll = mentionAll,
            QuoteReply = quoteReply,
            DeliveryState = ok ? MessageDeliveryState.Sent : MessageDeliveryState.Failed,
            CreatedAtUtc = createdAtUnixMs > 0
                ? DateTimeOffset.FromUnixTimeMilliseconds(createdAtUnixMs)
                : time.GetUtcNow(),
        };

    private async Task CacheSentAsync(Guid roomId, ChatMessageItem sent, CancellationToken ct)
    {
        try
        {
            if (!channelRooms.Contains(roomId))
            {
                sent = sent with { QuoteReply = StoredQuote.Neutral(sent.QuoteReply, state.QuoteAuthorFallback) };
            }

            // ModSeq 0: the next delta sync replaces this row; highest_mod_seq is untouched. The reply names no end, so a
            // disappearing message gets its end from that sync.
            await store.UpsertMessagesAsync(roomId, [new StoredMessage(sent, 0)], ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The cache is best-effort; a failed write never fails the send.
        }
    }
}
