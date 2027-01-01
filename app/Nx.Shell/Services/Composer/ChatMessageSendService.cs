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
using Nx.UI.Core.Storage.Abstractions;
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
    private readonly SentMessageRecorder _recorder = new(channelRooms, store, state);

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
            ChatMessageItem refusal = this.BuildSent(roomId, clientMessageId, body, quoteReply, false, false, false, Guid.Empty, 0, 0, mentions, mentionAll);
            return refusal with { IsRefusalTransient = SendRefusal.IsTransient(rejection) };
        }

        ChatMessageItem sent = this.BuildSent(
            roomId, clientMessageId, body, quoteReply, false, false, outcome.IsOk, outcome.MessageId, outcome.RoomSeq,
            outcome.CreatedAtUnixMs, mentions, mentionAll);
        sent = sent with { IsRefusalTransient = !outcome.IsOk && SendRefusal.IsTransient(outcome.Status) };
        if (outcome.IsOk)
        {
            await _recorder.CacheAsync(sent, ct).ConfigureAwait(false);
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
            return this.BuildSent(roomId, clientMessageId, body, quoteReply, true, isInternalNote, false, Guid.Empty, 0, 0, [], false);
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
            ChatMessageItem refusal = this.BuildSent(roomId, clientMessageId, body, quoteReply, true, isInternalNote, false, Guid.Empty, 0, 0, [], false);
            return refusal with { IsRefusalTransient = SendRefusal.IsTransient(rejection) };
        }

        ChatMessageItem sent = this.BuildSent(
            roomId, clientMessageId, body, quoteReply, true, isInternalNote, outcome.IsOk, outcome.MessageId, outcome.Seq,
            outcome.CreatedAtUnixMs, [], false);
        return await _recorder.ApplyChannelAnswerAsync(sent, outcome, deadline, quoteSent: quoteReply is not null, ct).ConfigureAwait(false);
    }

    private ChatMessageItem BuildSent(
        Guid roomId,
        Guid clientMessageId,
        string body,
        QuoteReplyPreview? quoteReply,
        bool isChannel,
        bool isInternalNote,
        bool ok,
        Guid serverMessageId,
        long seq,
        long createdAtUnixMs,
        Guid[] mentions,
        bool mentionAll)
        => SentMessageFactory.Create(state, time, isChannel, roomId, clientMessageId, body, ok, ok ? serverMessageId : Guid.Empty, seq, createdAtUnixMs) with
        {
            IsInternalNote = isInternalNote,
            MentionedMemberIds = mentions,
            MentionAll = mentionAll,
            QuoteReply = quoteReply,
        };
}
