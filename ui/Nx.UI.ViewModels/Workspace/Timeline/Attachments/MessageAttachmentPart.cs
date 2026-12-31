// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Text;

namespace Nx.UI.ViewModels.Workspace.Timeline.Attachments;

/// <summary>The unchanging presentation of a row's attachment.</summary>
public sealed record MessageAttachmentPart(
    Guid ObjectId,
    string FileName,
    string DisplayFileName,
    string SizeLabel,
    bool IsImage,
    bool IsVideo,
    int BadgeKind,
    string ExtensionBadgeText,
    byte[]? ImageBytes,
    long SizeBytes,
    int ImageWidth,
    int ImageHeight)
{
    /// <summary>Builds the part from the attachment of a message.</summary>
    public static MessageAttachmentPart From(ChatAttachmentPreview attachment)
    {
        ArgumentNullException.ThrowIfNull(attachment);
        (int badgeKind, string badgeText) = FileBadgeClassifier.Classify(attachment.FileName, attachment.IsImage);
        return new MessageAttachmentPart(
            attachment.ObjectId,
            attachment.FileName,
            FileBadgeClassifier.FormatMiddleEllipsis(attachment.FileName, 34),
            attachment.FileSizeLabel,
            attachment.IsImage,
            attachment.IsVideo,
            badgeKind,
            badgeText,
            attachment.ImageBytes,
            attachment.SizeBytes,
            attachment.ImageWidth,
            attachment.ImageHeight);
    }
}
