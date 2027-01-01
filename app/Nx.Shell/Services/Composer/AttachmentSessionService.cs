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
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Core.Text;

namespace Nx.Shell.Services.Composer;

/// <summary>Uploads one file and sends it as a chat message, or as an omnichannel reply when the room is a customer conversation.</summary>
internal sealed class AttachmentSessionService
{
    private readonly IChatMessageSocketClient _messages;
    private readonly IChannelMessageSocketClient _channelMessages;
    private readonly WorkspaceObjectTransferService _objectTransfer;
    private readonly ChannelRoomStore _channelRooms;
    private readonly ILocalWorkspaceStore _store;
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
        _store = store;
        _state = state;
        _time = time;
    }

    public async Task<ChatMessageItem> SendAsync(
        Guid roomId,
        Guid clientMessageId,
        PickedMediaFile file,
        string captionBody,
        QuoteReplyPreview? quoteReply,
        IReadOnlyList<Guid> mentionIds,
        bool mentionAll,
        CancellationToken ct,
        bool repeat = false)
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

        ChatMessageItem built = this.Build(roomId, clientMessageId, effectiveBody, quoteReply, objectId, file, ack.IsOk, ack.MessageId, ack.RoomSeq, ack.CreatedAtUnixMs, isChannel: false);
        return built with
        {
            IsRefusalTransient = !ack.IsOk && SendRefusal.IsTransient(ack.Status),
            MentionedMemberIds = mentionIds,
            MentionAll = mentionAll,
        };
    }

    public async Task<ChatMessageItem> ForwardAsync(
        Guid roomId,
        Guid clientMessageId,
        ChatAttachmentPreview attachment,
        string captionBody,
        CancellationToken ct)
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
        return new ChatMessageItem
        {
            MessageId = answer is { } stored && stored.MessageId != Guid.Empty ? stored.MessageId : clientMessageId,
            RoomId = roomId,
            RoomSeq = answer?.RoomSeq ?? 0,
            ClientMessageId = clientMessageId,
            SenderId = _state.Account.MemberId,
            SenderName = _state.Account.DisplayName,
            SenderColorIndex = AvatarPalette.FromId(_state.Account.MemberId),
            IsMine = true,
            Body = body,
            Attachment = clone,
            DeliveryState = answer is { IsOk: true } ? MessageDeliveryState.Sent : MessageDeliveryState.Failed,
            IsRefusalTransient = transient,
            CreatedAtUtc = answer is { CreatedAtUnixMs: > 0 } dated ? DateTimeOffset.FromUnixTimeMilliseconds(dated.CreatedAtUnixMs) : _time.GetUtcNow(),
        };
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
        // The server has queued the reply, and only its change says the platform took it.
        sent = sent with
        {
            IsAwaitingPlatform = outcome.IsOk,
            IsRefusedAsLate = outcome.ReplyWindowClosed,
            IsRefusalTransient = !outcome.IsOk && !outcome.ReplyWindowClosed && SendRefusal.IsTransient(outcome.Status),
        };
        if (outcome.Status == OpStatus.Unavailable)
        {
            await _channelRooms.UpdateAsync(room.RoomId, r => r with { IsExternalSendUnavailable = true }, ct).ConfigureAwait(false);
            if (_channelRooms.TryGet(room.RoomId, out ConversationRoomItem? updated))
            {
                _channelRooms.RaiseRoomChanged(updated);
            }
        }

        if (outcome.ReplyWindowClosed)
        {
            await _channelRooms.MarkReplyRefusedAsLateAsync(room.RoomId, deadline, ct).ConfigureAwait(false);
        }

        if (outcome.IsOk)
        {
            try
            {
                await _store.UpsertMessagesAsync(room.RoomId, [new StoredMessage(sent, 0)], ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The cache is best-effort; a failed write never fails the send.
            }
        }

        return sent;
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
        => new()
        {
            MessageId = messageId == Guid.Empty ? clientMessageId : messageId,
            RoomId = roomId,
            RoomSeq = seq,
            ClientMessageId = clientMessageId,
            SenderId = _state.Account.MemberId,
            SenderName = _state.Account.DisplayName,
            SenderColorIndex = isChannel ? 0 : AvatarPalette.FromId(_state.Account.MemberId),
            IsMine = true,
            Body = body,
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
            DeliveryState = ok ? MessageDeliveryState.Sent : MessageDeliveryState.Failed,
            CreatedAtUtc = createdAtUnixMs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(createdAtUnixMs) : _time.GetUtcNow(),
        };
}
