// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Shell.Services.Abstractions;
using Nx.Shell.Services.Omnichannel;
using Nx.Shell.Services.Storage;
using Nx.Socket.Chat.Abstractions;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Connection;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Messages;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Messages.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Storage.Abstractions;

namespace Nx.Shell.Services.Composer;

/// <summary>Uploads one file and sends it as a chat message, or as an omnichannel reply when the room is a customer conversation.</summary>
internal sealed class AttachmentSessionService : IAttachmentWorkspaceSession
{
    private readonly IChatMessageSocketClient _messages;
    private readonly IChannelMessageSocketClient _channelMessages;
    private readonly WorkspaceObjectTransferService _objectTransfer;
    private readonly ChannelRoomStore _channelRooms;
    private readonly SentMessageRecorder _recorder;
    private readonly IWorkspaceSessionState _state;
    private readonly TimeProvider _time;

    public AttachmentSessionService(
        IChatMessageSocketClient messages,
        IChannelMessageSocketClient channelMessages,
        WorkspaceObjectTransferService objectTransfer,
        ChannelRoomStore channelRooms,
        ILocalWorkspaceStore store,
        IWorkspaceSessionState state,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(channelMessages);
        ArgumentNullException.ThrowIfNull(objectTransfer);
        ArgumentNullException.ThrowIfNull(channelRooms);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(time);
        _messages = messages;
        _channelMessages = channelMessages;
        _objectTransfer = objectTransfer;
        _channelRooms = channelRooms;
        _recorder = new SentMessageRecorder(channelRooms, store, state);
        _state = state;
        _time = time;
    }

    public Task<ChatMessageItem> SendAttachmentMessageAsync(
        Guid roomId,
        Guid clientMessageId,
        PickedMediaFile file,
        string captionBody,
        QuoteReplyPreview? quoteReply,
        IReadOnlyList<Guid> mentionIds,
        bool mentionAll,
        CancellationToken ct = default)
        => this.SendAsync(roomId, clientMessageId, file, captionBody, quoteReply, mentionIds, mentionAll, repeat: false, ct);

    public Task<ChatMessageItem> RepeatAttachmentMessageAsync(
        Guid roomId,
        Guid clientMessageId,
        PickedMediaFile file,
        string captionBody,
        QuoteReplyPreview? quoteReply,
        IReadOnlyList<Guid> mentionIds,
        bool mentionAll,
        CancellationToken ct = default)
        => this.SendAsync(roomId, clientMessageId, file, captionBody, quoteReply, mentionIds, mentionAll, repeat: true, ct);

    private async Task<ChatMessageItem> SendAsync(
        Guid roomId,
        Guid clientMessageId,
        PickedMediaFile file,
        string captionBody,
        QuoteReplyPreview? quoteReply,
        IReadOnlyList<Guid> mentionIds,
        bool mentionAll,
        bool repeat,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(mentionIds);
        if (_channelRooms.TryGet(roomId, out ConversationRoomItem? room))
        {
            return await this.SendToCustomerAsync(room, clientMessageId, file, captionBody?.Trim() ?? string.Empty, quoteReply, repeat, ct).ConfigureAwait(false);
        }

        string effectiveBody = string.IsNullOrWhiteSpace(captionBody) ? file.FileName : captionBody.Trim();
        (OpStatus uploadStatus, Guid objectId) = await this.UploadAsync(roomId, file, ct).ConfigureAwait(false);
        if (uploadStatus != OpStatus.Ok)
        {
            ChatMessageItem unstored = this.Build(roomId, clientMessageId, effectiveBody, quoteReply, Guid.Empty, file, false, Guid.Empty, 0, 0, isChannel: false);
            return Refused(unstored, uploadStatus) with { MentionedMemberIds = mentionIds, MentionAll = mentionAll };
        }

        SendMessageOutcome ack;
        try
        {
            ack = await _messages.SendMessageAsync(
                roomId,
                clientMessageId,
                effectiveBody,
                quoteReply?.TargetMessageId,
                mentionIds.Count == 0 ? null : [.. mentionIds],
                mentionAll: mentionAll,
                attachmentObjectId: objectId,
                ct: ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (RequestRejectionMapper.TryMap(ex, out OpStatus rejection))
        {
            ChatMessageItem refusal = this.Build(roomId, clientMessageId, effectiveBody, quoteReply, objectId, file, false, Guid.Empty, 0, 0, isChannel: false);
            return refusal with { IsRefusalTransient = SendRefusal.IsTransient(rejection), MentionedMemberIds = mentionIds, MentionAll = mentionAll };
        }

        ChatMessageItem built = this.Build(roomId, clientMessageId, effectiveBody, quoteReply, objectId, file, ack.IsOk, ack.MessageId, ack.RoomSeq, ack.CreatedAtUnixMs, isChannel: false) with
        {
            IsRefusalTransient = !ack.IsOk && SendRefusal.IsTransient(ack.Status),
            MentionedMemberIds = mentionIds,
            MentionAll = mentionAll,
        };
        if (ack.IsOk)
        {
            await _recorder.CacheAsync(built, ct).ConfigureAwait(false);
        }

        return built;
    }

    public async Task<ChatMessageItem> ForwardAttachmentMessageAsync(
        Guid roomId,
        Guid clientMessageId,
        ChatAttachmentPreview attachment,
        string captionBody,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(attachment);
        string body = string.IsNullOrWhiteSpace(captionBody) ? attachment.FileName : captionBody.Trim();
        SendMessageOutcome? answer = null;
        bool transient;
        try
        {
            answer = await _messages.SendMessageAsync(
                roomId,
                clientMessageId,
                body,
                null,
                mentionIds: null,
                mentionAll: false,
                attachmentObjectId: attachment.ObjectId,
                ct: ct).ConfigureAwait(false);
            transient = !answer.IsOk && SendRefusal.IsTransient(answer.Status);
        }
        catch (Exception ex) when (RequestRejectionMapper.TryMap(ex, out OpStatus rejection))
        {
            transient = SendRefusal.IsTransient(rejection);
        }

        // The server stores the clone under the client message id, so the preview carries that id as its object id.
        ChatAttachmentPreview clone = ChatAttachmentPreview.Create(
            clientMessageId,
            attachment.FileName,
            attachment.ContentType,
            attachment.SizeBytes,
            attachment.ImageBytes,
            attachment.ImageWidth,
            attachment.ImageHeight);
        ChatMessageItem row = SentMessageFactory.Create(
            _state,
            _time,
            isChannel: false,
            roomId,
            clientMessageId,
            body,
            ok: answer is { IsOk: true },
            answer?.MessageId ?? Guid.Empty,
            answer?.RoomSeq ?? 0,
            answer?.CreatedAtUnixMs ?? 0);
        row = row with { Attachment = clone, IsRefusalTransient = transient };
        if (answer is { IsOk: true })
        {
            await _recorder.CacheAsync(row, ct).ConfigureAwait(false);
        }

        return row;
    }

    private async Task<ChatMessageItem> SendToCustomerAsync(
        ConversationRoomItem room,
        Guid clientMessageId,
        PickedMediaFile file,
        string caption,
        QuoteReplyPreview? quoteReply,
        bool repeat,
        CancellationToken ct)
    {
        // Note mode never reaches here: the composer refuses staging in note mode and blocks sending a file staged earlier.
        // Refused before any upload (the server would return Invalid, leaving an orphan object); a caption the channel cannot carry is split server-side unless the platform text could never be delivered.
        // A repeat is not refused here: the server may hold the message and says so.
        if (!repeat && (quoteReply is not null
            || room.IsExternalSendUnavailable
            || room.IsReplyWindowClosed(_time.GetUtcNow())
            || !GroupConversationPolicy.AllowsSend(room)
            || ChannelContentGate.Evaluate(room.ExternalChannel, file.ContentType, file.Data.LongLength, caption.Length) != ChannelContentVerdict.Accepted))
        {
            ChatMessageItem refused = this.Build(room.RoomId, clientMessageId, caption, quoteReply, Guid.Empty, null, false, Guid.Empty, 0, 0, isChannel: true);
            bool late = room.IsReplyWindowClosed(_time.GetUtcNow());
            return refused with { IsRefusedAsLate = late, IsRefusalTransient = !late && room.IsExternalSendUnavailable };
        }

        (OpStatus uploadStatus, Guid objectId) = await this.UploadAsync(Guid.Empty, file, ct).ConfigureAwait(false);
        if (uploadStatus != OpStatus.Ok)
        {
            ChatMessageItem unstored = this.Build(room.RoomId, clientMessageId, caption, quoteReply, Guid.Empty, file, false, Guid.Empty, 0, 0, isChannel: true);
            return Refused(unstored, uploadStatus);
        }

        DateTimeOffset? deadline = _channelRooms.ReplyDeadlineOf(room.RoomId);
        SendChannelMessageOutcome outcome;
        try
        {
            outcome = await _channelMessages.SendChannelMessageAsync(room.RoomId, clientMessageId, caption, objectId, [], null, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (RequestRejectionMapper.TryMap(ex, out OpStatus rejection))
        {
            ChatMessageItem refusal = this.Build(room.RoomId, clientMessageId, caption, quoteReply, objectId, file, false, Guid.Empty, 0, 0, isChannel: true);
            return refusal with { IsRefusalTransient = SendRefusal.IsTransient(rejection) };
        }
        ChatMessageItem sent = this.Build(room.RoomId, clientMessageId, caption, quoteReply, objectId, file, outcome.IsOk, outcome.MessageId, outcome.Seq, outcome.CreatedAtUnixMs, isChannel: true);
        // A file goes without its quote, so no refusal is about one.
        return await _recorder.ApplyChannelAnswerAsync(sent, outcome, deadline, quoteSent: false, ct).ConfigureAwait(false);
    }

    // Conflict is the upload request's storage-full answer. It passes once the limit is raised or files are deleted, so the
    // message is held and can be sent again.
    private static ChatMessageItem Refused(ChatMessageItem unstored, OpStatus uploadStatus)
        => uploadStatus == OpStatus.Conflict
            ? unstored with { IsRefusalTransient = true, FailureReason = MessageFailureReason.StorageFull }
            : unstored with { IsRefusalTransient = SendRefusal.IsTransient(uploadStatus) };

    // A refused upload is an answer like any other; only silence is left to the caller.
    private async Task<(OpStatus Status, Guid ObjectId)> UploadAsync(Guid roomId, PickedMediaFile file, CancellationToken ct)
    {
        try
        {
            (OpStatus status, Guid objectId) = await _objectTransfer
                .UploadAndCommitAsync(StorageObjectPurpose.ChatAttachment, roomId, file, ct)
                .ConfigureAwait(false);
            return (status == OpStatus.Ok && objectId == Guid.Empty ? OpStatus.Fault : status, objectId);
        }
        catch (Exception ex) when (RequestRejectionMapper.TryMap(ex, out OpStatus rejection))
        {
            return (rejection, Guid.Empty);
        }
    }

    private ChatMessageItem Build(
        Guid roomId,
        Guid clientMessageId,
        string body,
        QuoteReplyPreview? quoteReply,
        Guid objectId,
        PickedMediaFile? file,
        bool ok,
        Guid messageId,
        long seq,
        long createdAtUnixMs,
        bool isChannel)
        => SentMessageFactory.Create(_state, _time, isChannel, roomId, clientMessageId, body, ok, messageId, seq, createdAtUnixMs) with
        {
            QuoteReply = quoteReply,
            Attachment = file is null
                ? null
                : ChatAttachmentPreview.Create(
                    objectId,
                    file.FileName,
                    file.ContentType,
                    file.Data.LongLength,
                    file.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase) ? file.Data : null,
                    file.ImageWidth,
                    file.ImageHeight),
        };
}
