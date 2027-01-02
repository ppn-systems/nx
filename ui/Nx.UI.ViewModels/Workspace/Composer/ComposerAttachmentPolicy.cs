// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;

namespace Nx.UI.ViewModels.Workspace.Composer;

/// <summary>Decides whether a picked file may be staged in a customer conversation, from the shared per-channel capability table.</summary>
internal static class ComposerAttachmentPolicy
{
    /// <summary>Returns <see langword="null"/> when <paramref name="file"/> may be staged, otherwise the resx key of the refusal.</summary>
    internal static string? RefusalKey(ChannelKind? channel, bool isInternalNote, PickedMediaFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (isInternalNote)
        {
            return nameof(LocalizationService.ComposerAttachmentNoteNotAllowed);
        }

        ChannelContentVerdict verdict = ChannelContentGate.Evaluate(channel, file.ContentType, file.Data.LongLength, 0);
        if (verdict == ChannelContentVerdict.TypeNotAccepted)
        {
            return nameof(LocalizationService.ComposerAttachmentKindNotAccepted);
        }

        return verdict == ChannelContentVerdict.TooLarge ? nameof(LocalizationService.ComposerAttachmentTooLarge) : null;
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
