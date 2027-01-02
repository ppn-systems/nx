// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Messages.Abstractions;
using Nx.UI.Core.Rooms;

namespace Nx.UI.Tests.Fixtures.FakeWorkspace;

public sealed partial class FakeWorkspaceSession
{
    private FakeAttachments? _attachmentsCalls;

    /// <inheritdoc />
    public IAttachmentWorkspaceSession Attachments => _attachmentsCalls ??= new FakeAttachments(this);

    private sealed class FakeAttachments(FakeWorkspaceSession session) : IAttachmentWorkspaceSession
    {
        /// <inheritdoc />
        public Task<ChatMessageItem> SendAttachmentMessageAsync(
            Guid roomId,
            Guid clientMessageId,
            PickedMediaFile file,
            string captionBody,
            QuoteReplyPreview? quoteReply,
            IReadOnlyList<Guid> mentionIds,
            bool mentionAll,
            CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(file);
            _ = ct;

            if (!session._rooms.TryGetValue(roomId, out ConversationRoomItem? room))
            {
                throw new InvalidOperationException("Room not found in fake session.");
            }

            Guid objectId = session.StageObject(file.Data);
            bool isImage = file.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase);
            if (isImage)
            {
                // Sent images are "on this device" (mirrors the real client's upload write-through to the media cache).
                _ = session._locallyCachedImageObjects.Add(objectId);
            }

            string body = string.IsNullOrWhiteSpace(captionBody) ? file.FileName : captionBody.Trim();
            ChatAttachmentPreview attachment = ChatAttachmentPreview.Create(
                objectId,
                file.FileName,
                file.ContentType,
                file.Data.LongLength,
                isImage ? file.Data : null,
                file.ImageWidth,
                file.ImageHeight);

            ChatMessageItem msg = session.AppendOutgoingMessage(
                room,
                clientMessageId,
                body,
                isInternalNote: false,
                quoteReply,
                attachment,
                previewText: file.FileName);

            return Task.FromResult(msg with { MentionedMemberIds = [.. mentionIds], MentionAll = mentionAll });
        }

        /// <inheritdoc />
        public Task<ChatMessageItem> RepeatAttachmentMessageAsync(
            Guid roomId,
            Guid clientMessageId,
            PickedMediaFile file,
            string captionBody,
            QuoteReplyPreview? quoteReply,
            IReadOnlyList<Guid> mentionIds,
            bool mentionAll,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        /// <inheritdoc />
        public Task<ChatMessageItem> ForwardAttachmentMessageAsync(
            Guid roomId,
            Guid clientMessageId,
            ChatAttachmentPreview attachment,
            string captionBody,
            CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
