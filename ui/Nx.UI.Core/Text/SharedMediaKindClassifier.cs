// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using Nx.UI.Core.Messages;

namespace Nx.UI.Core.Text;

/// <summary>Single owner of the content-type and extension mapping behind <see cref="SharedMediaKind"/>.</summary>
public static class SharedMediaKindClassifier
{
    /// <summary>Classifies an attachment; the first matching rule wins (content type, image hint, video name, document content type, extension).</summary>
    /// <param name="contentType">MIME type, possibly with parameters; may be null or empty.</param>
    /// <param name="fileName">File name used for extension fallbacks; may be null or empty.</param>
    /// <param name="isImageHint">True when the source already knows the attachment is an image.</param>
    public static SharedMediaKind Classify(string? contentType, string? fileName, bool isImageHint = false)
    {
        string type = NormalizeContentType(contentType);
        if (type.StartsWith("video/", StringComparison.Ordinal))
        {
            return SharedMediaKind.Video;
        }

        if (isImageHint || type.StartsWith("image/", StringComparison.Ordinal))
        {
            return SharedMediaKind.Image;
        }

        if (ChatAttachmentPreview.IsVideoAttachment(null, fileName))
        {
            return SharedMediaKind.Video;
        }

        SharedMediaKind byType = type switch
        {
            "application/pdf" => SharedMediaKind.Pdf,
            "application/msword" or "application/vnd.openxmlformats-officedocument.wordprocessingml.document" => SharedMediaKind.Word,
            "application/vnd.ms-powerpoint" or "application/vnd.openxmlformats-officedocument.presentationml.presentation" => SharedMediaKind.PowerPoint,
            "application/vnd.ms-excel" or "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" => SharedMediaKind.Excel,
            _ => SharedMediaKind.Other,
        };
        if (byType != SharedMediaKind.Other)
        {
            return byType;
        }

        string extension = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();
        return extension switch
        {
            ".pdf" => SharedMediaKind.Pdf,
            ".doc" or ".docx" or ".docm" or ".dot" or ".dotx" => SharedMediaKind.Word,
            ".ppt" or ".pptx" or ".pptm" or ".pps" or ".ppsx" => SharedMediaKind.PowerPoint,
            ".xls" or ".xlsx" or ".xlsm" or ".xlsb" or ".csv" => SharedMediaKind.Excel,
            _ => SharedMediaKind.Other,
        };
    }

    private static string NormalizeContentType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return string.Empty;
        }

        int semicolon = contentType.IndexOf(';', StringComparison.Ordinal);
        string head = semicolon >= 0 ? contentType[..semicolon] : contentType;
        return head.Trim().ToLowerInvariant();
    }
}
