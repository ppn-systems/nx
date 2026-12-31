// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Threading.Tasks;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Text;

namespace Nx.UI.ViewModels.Shell;

/// <summary>Builds the composer attachment preview and picked media file for a saved screen capture.</summary>
internal sealed class ScreenshotAttachmentFactory
{
    private readonly LocalizationService _loc;

    /// <summary>Initializes a new <see cref="ScreenshotAttachmentFactory"/>.</summary>
    /// <param name="localization">Localized preview strings.</param>
    public ScreenshotAttachmentFactory(LocalizationService localization)
    {
        ArgumentNullException.ThrowIfNull(localization);
        _loc = localization;
    }

    /// <summary>Reads the saved capture and builds its preview and picked file.</summary>
    /// <param name="outcome">A successful capture outcome.</param>
    /// <param name="includeAppWindow">Whether the capture included the app window chrome.</param>
    /// <returns>The preview, and the picked file when the saved file is readable and not empty.</returns>
    public async Task<(ChatAttachmentPreview Preview, PickedMediaFile? Picked)> BuildAsync(ScreenCaptureOutcome outcome, bool includeAppWindow)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        string fileName = Path.GetFileName(outcome.SavedFilePath);
        byte[]? bytes = File.Exists(outcome.SavedFilePath)
            ? await File.ReadAllBytesAsync(outcome.SavedFilePath).ConfigureAwait(true)
            : null;
        PickedMediaFile? picked = bytes is { Length: > 0 }
            ? new PickedMediaFile
            {
                FileName = fileName,
                ContentType = "image/png",
                Data = bytes,
            }
            : null;
        ChatAttachmentPreview preview = new()
        {
            FileName = fileName,
            ContentType = "image/png",
            SizeBytes = outcome.ByteLength,
            FileSizeLabel = StorageSizeFormatter.FormatBytes(outcome.ByteLength),
            PreviewTitle = _loc.Get("CapturedImagePreviewTitle"),
            PreviewSummary = includeAppWindow
                ? _loc.Get("CapturedImageWithWindowSummary")
                : _loc.Get("CapturedImageCleanSummary"),
            IsImage = true,
            ImageBytes = bytes,
        };

        return (preview, picked);
    }
}
