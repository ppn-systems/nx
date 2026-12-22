// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Localization;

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
            LastMessageAttachmentKind.None or _ => string.Empty,
        };
    }
}
