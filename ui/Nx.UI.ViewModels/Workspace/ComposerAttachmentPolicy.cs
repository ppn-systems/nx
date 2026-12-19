// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>Decides whether a picked file may be staged in a customer conversation, from the shared per-channel capability table.</summary>
internal static class ComposerAttachmentPolicy
{
    /// <summary>Returns <see langword="null"/> when <paramref name="file"/> may be staged, otherwise the resx key of the refusal.</summary>
    internal static string? RefusalKey(ExternalChannelKind channel, bool isInternalNote, PickedMediaFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (isInternalNote)
        {
            return "ComposerAttachmentNoteNotAllowed";
        }

        ChannelKind? kind = channel switch
        {
            ExternalChannelKind.ZaloPersonal => ChannelKind.ZaloPersonal,
            ExternalChannelKind.FacebookMessenger => ChannelKind.FacebookPage,
            ExternalChannelKind.None => null,
            _ => null,
        };
        ChannelAttachmentRule? rule = kind is null ? null : ChannelAttachmentCapabilities.Find(kind.Value, file.ContentType);
        if (rule is null)
        {
            return "ComposerAttachmentKindNotAccepted";
        }

        return file.Data.LongLength > rule.MaxBytes ? "ComposerAttachmentTooLarge" : null;
    }

    /// <summary>Builds the pending-attachment preview shown in the composer before the file is uploaded.</summary>
    internal static ChatAttachmentPreview CreatePreview(PickedMediaFile file, bool isImage)
    {
        ArgumentNullException.ThrowIfNull(file);
        return ChatAttachmentPreview.Create(
            Guid.Empty,
            file.FileName,
            file.ContentType,
            file.Data.LongLength,
            isImage ? file.Data : null,
            file.ImageWidth,
            file.ImageHeight);
    }
}
