// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Messages.Abstractions;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Storage.Abstractions;

namespace Nx.UI.Tests.Fixtures.FakeWorkspace;

public sealed partial class FakeWorkspaceSession
{
    private FakeMessageActions? _messageActionsCalls;

    /// <inheritdoc />
    public IChatMessageActionWorkspaceSession MessageActions => _messageActionsCalls ??= new FakeMessageActions(this);

    private sealed class FakeMessageActions(FakeWorkspaceSession session) : IChatMessageActionWorkspaceSession
    {
        /// <inheritdoc />
        public Task<OpStatus> EditMessageAsync(Guid roomId, Guid messageId, string body, CancellationToken ct = default)
            => throw new NotSupportedException();

        /// <inheritdoc />
        public Task<OpStatus> RecallMessageAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
            => throw new NotSupportedException();

        /// <inheritdoc />
        public Task<OpStatus> HideMessageForMeAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
        {
            _ = ct;
            bool removed = session._messages.TryGetValue(roomId, out List<ChatMessageItem>? list) && list.RemoveAll(m => m.MessageId == messageId) > 0;
            return Task.FromResult(removed ? OpStatus.Ok : OpStatus.NotFound);
        }

        /// <inheritdoc />
        public Task<OpStatus> SetMessagePinnedAsync(
            Guid roomId,
            Guid messageId,
            bool isPinned,
            CancellationToken ct = default)
            => throw new NotSupportedException();
    }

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

    private FakeChannelRecall? _channelRecallCalls;

    /// <inheritdoc />
    public IChannelMessageRecallWorkspaceSession ChannelRecall => _channelRecallCalls ??= new FakeChannelRecall();

    private sealed class FakeChannelRecall : IChannelMessageRecallWorkspaceSession
    {
        /// <inheritdoc />
        public Task<ChannelRecallResult> RecallChannelMessageAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private FakeReactions? _reactionsCalls;

    /// <inheritdoc />
    public IReactionWorkspaceSession Reactions => _reactionsCalls ??= new FakeReactions(this);

    private sealed class FakeReactions(FakeWorkspaceSession session) : IReactionWorkspaceSession
    {
        /// <inheritdoc />
        public Task<(OpStatus Status, IReadOnlyList<ReactionSummaryItem> Reactions)> ToggleReactionAsync(
            Guid roomId,
            Guid messageId,
            string emoji,
            CancellationToken ct = default)
        {
            _ = ct;
            if (!session._messages.TryGetValue(roomId, out List<ChatMessageItem>? list))
            {
                return Task.FromResult<(OpStatus Status, IReadOnlyList<ReactionSummaryItem> Reactions)>((OpStatus.NotFound, []));
            }

            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].MessageId != messageId)
                {
                    continue;
                }

                List<ReactionSummaryItem> updated = [.. list[i].Reactions];
                int idx = updated.FindIndex(r => string.Equals(r.Emoji, emoji, StringComparison.Ordinal));
                if (idx >= 0)
                {
                    ReactionSummaryItem existing = updated[idx];
                    if (existing.ReactedByMe)
                    {
                        if (existing.Count <= 1)
                        {
                            updated.RemoveAt(idx);
                        }
                        else
                        {
                            updated[idx] = existing with { Count = existing.Count - 1, ReactedByMe = false };
                        }
                    }
                    else
                    {
                        updated[idx] = existing with { Count = existing.Count + 1, ReactedByMe = true };
                    }
                }
                else
                {
                    updated.Add(new ReactionSummaryItem(emoji, 1, true));
                }

                list[i] = list[i] with { Reactions = updated };
                return Task.FromResult<(OpStatus Status, IReadOnlyList<ReactionSummaryItem> Reactions)>((OpStatus.Ok, updated));
            }

            return Task.FromResult<(OpStatus Status, IReadOnlyList<ReactionSummaryItem> Reactions)>((OpStatus.NotFound, []));
        }
    }

    private FakeObjects? _objectsCalls;

    /// <inheritdoc />
    public IObjectStorageWorkspaceSession Objects => _objectsCalls ??= new FakeObjects(this);

    private sealed class FakeObjects(FakeWorkspaceSession session) : IObjectStorageWorkspaceSession
    {
        /// <inheritdoc />
        public Task<byte[]?> DownloadObjectBytesAsync(Guid objectId, CancellationToken ct = default)
        {
            _ = ct;
            return Task.FromResult(session._objectBytes.GetValueOrDefault(objectId));
        }

        /// <inheritdoc />
        public bool IsObjectCachedLocally(Guid objectId) => session._locallyCachedImageObjects.Contains(objectId);

        /// <inheritdoc />
        public Task<byte[]?> TryReadCachedObjectBytesAsync(Guid objectId, CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
