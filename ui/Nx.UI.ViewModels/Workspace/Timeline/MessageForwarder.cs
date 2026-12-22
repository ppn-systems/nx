// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Rooms;

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>Opens the share dialog and sends a message on to the chosen rooms.</summary>
internal sealed class MessageForwarder
{
    private readonly IWorkspaceSession _session;
    private readonly RoomStateCache _cache;
    private readonly ActiveRoomViewModel _room;
    private readonly ConversationLabelManagerViewModel _labelManager;
    private readonly Action<Guid, ChatMessageItem> _append;

    public MessageForwarder(
        IWorkspaceSession session,
        RoomStateCache cache,
        ActiveRoomViewModel room,
        ConversationLabelManagerViewModel labelManager,
        LocalizationService loc,
        Action<Guid, ChatMessageItem> append)
    {
        _session = session;
        _cache = cache;
        _room = room;
        _labelManager = labelManager;
        _append = append;
        this.Modal = new ShareMessageModalViewModel(loc, this.ForwardAsync);
    }

    public ShareMessageModalViewModel Modal { get; }

    /// <summary>Opens the share dialog for <paramref name="message"/> unless its room blocks sharing.</summary>
    public void Open(ChatMessageItem message)
    {
        if (_room.IsRoomSharingBlocked(message.RoomId))
        {
            return;
        }

        List<ConversationLabelItem> labels = new(_labelManager.Items.Count);
        for (int i = 0; i < _labelManager.Items.Count; i++)
        {
            ConversationLabelOptionViewModel item = _labelManager.Items[i];
            labels.Add(new ConversationLabelItem
            {
                LabelId = item.LabelId,
                Name = item.Name,
                ColorIndex = (byte)item.ColorIndex,
                SortOrder = item.SortOrder,
                RoomIds = item.RoomIds,
            });
        }

        this.Modal.Open(message, _cache.Rooms, labels);
    }

    private async Task ForwardAsync(
        ChatMessageItem sourceMessage,
        IReadOnlyList<Guid> targetRoomIds,
        string descriptionText)
    {
        if (_room.IsRoomSharingBlocked(sourceMessage.RoomId))
        {
            return;
        }

        ChatAttachmentPreview? attachment = sourceMessage.Attachment is { ObjectId: var objectId } && objectId != Guid.Empty
            ? sourceMessage.Attachment
            : null;
        bool sourceIsInternal = _cache.FindRoom(sourceMessage.RoomId) is { ExternalChannel: null };
        string caption = sourceMessage.Body ?? string.Empty;

        for (int i = 0; i < targetRoomIds.Count; i++)
        {
            Guid targetRoomId = targetRoomIds[i];
            bool targetIsInternal = _cache.FindRoom(targetRoomId) is { ExternalChannel: null };
            if (attachment is not null && sourceIsInternal && targetIsInternal)
            {
                ChatMessageItem forwarded = await _session.ForwardAttachmentMessageAsync(
                    targetRoomId,
                    Guid.CreateVersion7(),
                    attachment,
                    caption).ConfigureAwait(true);
                _append(targetRoomId, forwarded);
            }
            else
            {
                // Omnichannel objects are not forwardable files (the server rejects them): keep the text-only fallback.
                string forwardedBody = !string.IsNullOrWhiteSpace(caption) ? caption : (attachment?.FileName ?? string.Empty);
                if (!string.IsNullOrWhiteSpace(forwardedBody))
                {
                    ChatMessageItem sent = await _session.SendMessageAsync(
                        targetRoomId,
                        Guid.CreateVersion7(),
                        forwardedBody,
                        quoteReply: null,
                        isInternalNote: false,
                        mentionIds: [],
                        mentionAll: false,
                        channelMentions: []).ConfigureAwait(true);
                    _append(targetRoomId, sent);
                }
            }

            if (!string.IsNullOrWhiteSpace(descriptionText))
            {
                ChatMessageItem note = await _session.SendMessageAsync(
                    targetRoomId,
                    Guid.CreateVersion7(),
                    descriptionText,
                    quoteReply: null,
                    isInternalNote: false,
                    mentionIds: [],
                    mentionAll: false,
                    channelMentions: []).ConfigureAwait(true);
                _append(targetRoomId, note);
            }
        }
    }
}
