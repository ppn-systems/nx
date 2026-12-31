// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Text.MessageText;

namespace Nx.UI.Core.Text;

/// <summary>The words of a room list row about its last message, the same for a synced list and a pushed message.</summary>
public static class RoomPreviewText
{
    /// <summary>The name a colleague's message carries.</summary>
    /// <param name="senderId">The sender.</param>
    /// <param name="isErased">The sender's personal data was erased.</param>
    /// <param name="loc">The strings.</param>
    public static string SenderName(Guid senderId, bool isErased, LocalizationService loc)
    {
        ArgumentNullException.ThrowIfNull(loc);
        return isErased ? loc.Get("ErasedMemberName") : loc.Format("FallbackColleagueNameFormat", senderId.ToString("N")[..4]);
    }

    /// <summary>What stands before the preview: who wrote it.</summary>
    /// <param name="isMine">The member wrote it.</param>
    /// <param name="senderName">The name of the sender, for a message of someone else.</param>
    /// <param name="loc">The strings.</param>
    public static string SenderPrefix(bool isMine, string senderName, LocalizationService loc)
    {
        ArgumentNullException.ThrowIfNull(loc);
        return isMine ? loc.Get("PreviewSelfPrefix") : senderName + ": ";
    }

    /// <summary>The words that stand where an administrator removed a file; empty for <see cref="RemovedFileKind.None"/>.</summary>
    /// <param name="removed">What was removed.</param>
    /// <param name="loc">The strings.</param>
    public static string RemovedFileNotice(RemovedFileKind removed, LocalizationService loc)
    {
        ArgumentNullException.ThrowIfNull(loc);
        return removed switch
        {
            RemovedFileKind.Picture => loc.Get("PictureRemovedByAdministrator"),
            RemovedFileKind.File => loc.Get("FileRemovedByAdministrator"),
            RemovedFileKind.None or _ => string.Empty,
        };
    }

    /// <summary>What a preview of <paramref name="message"/> says it carries.</summary>
    /// <param name="message">The message.</param>
    public static LastMessageAttachmentKind AttachmentKindOf(ChatMessageItem message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return message.RemovedFile switch
        {
            RemovedFileKind.Picture => LastMessageAttachmentKind.RemovedPicture,
            RemovedFileKind.File => LastMessageAttachmentKind.RemovedFile,
            RemovedFileKind.None or _ => message.Attachment is { } file
                ? RoomPreviewRules.KindOfAttachment(file.ContentType, file.FileName)
                : LastMessageAttachmentKind.None,
        };
    }

    /// <summary>The preview itself: the text, cut short, or a label for what stands in its place.</summary>
    /// <param name="isRecalled">The message was recalled.</param>
    /// <param name="body">Its text.</param>
    /// <param name="attachment">Its attachment.</param>
    /// <param name="externalChannel">The platform of an omnichannel conversation, else <see langword="null"/>.</param>
    /// <param name="loc">The strings.</param>
    public static string Body(
        bool isRecalled,
        string? body,
        LastMessageAttachmentKind attachment,
        ChannelKind? externalChannel,
        LocalizationService loc)
    {
        ArgumentNullException.ThrowIfNull(loc);
        if (isRecalled)
        {
            return loc.Get("MessageRecalledShort");
        }

        if (!string.IsNullOrWhiteSpace(body))
        {
            return RoomPreviewRules.Cut(MessageBodyDisplay.Resolve(body, externalChannel, loc));
        }

        return attachment switch
        {
            LastMessageAttachmentKind.Image => loc.Get("PreviewImageAttachment"),
            LastMessageAttachmentKind.Video => loc.Get("PreviewVideoAttachment"),
            LastMessageAttachmentKind.File => loc.Get("PreviewFileAttachment"),
            LastMessageAttachmentKind.RemovedPicture => RemovedFileNotice(RemovedFileKind.Picture, loc),
            LastMessageAttachmentKind.RemovedFile => RemovedFileNotice(RemovedFileKind.File, loc),
            LastMessageAttachmentKind.None or _ => string.Empty,
        };
    }
}
