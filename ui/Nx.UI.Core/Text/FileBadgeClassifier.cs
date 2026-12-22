// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;

namespace Nx.UI.Core.Text;

/// <summary>
/// Classifies attachment file names into Zalo-style badge palettes and formats middle-truncated file names.
/// </summary>
public static class FileBadgeClassifier
{
    /// <summary>
    /// Classifies <paramref name="fileName"/> into a color palette index (<c>0..7</c>) and short uppercase badge label.
    /// </summary>
    public static (int Kind, string Text) Classify(string? fileName, bool isImageHint = false)
    {
        string ext = string.IsNullOrWhiteSpace(fileName)
            ? string.Empty
            : Path.GetExtension(fileName).TrimStart('.').ToUpperInvariant();

        if (isImageHint || ext is "PNG" or "JPG" or "JPEG" or "WEBP" or "BMP" or "GIF" or "SVG" or "HEIC")
        {
            return (7, "IMG");
        }

        if (string.IsNullOrWhiteSpace(ext))
        {
            return (6, "FILE");
        }

        return ext switch
        {
            "PDF" => (0, "PDF"),
            "DOC" or "DOCX" => (1, "DOC"),
            "TXT" or "MD" or "LOG" or "JSON" => (2, "TXT"),
            "XLS" or "XLSX" or "CSV" => (3, "XLS"),
            "MP4" or "MOV" or "MKV" or "WEBM" or "AVI" => (4, "VID"),
            "ZIP" or "RAR" or "7Z" or "TAR" or "GZ" => (5, "ZIP"),
            "PPT" or "PPTX" => (5, "PPT"),
            "MP3" or "M4A" or "AAC" or "OGG" or "WAV" => (4, "AUD"),
            _ => (6, ext.Length > 4 ? ext[..4] : ext),
        };
    }

    /// <summary>
    /// Shortens long file names using middle ellipsis while preserving the end of the stem and extension.
    /// </summary>
    public static string FormatMiddleEllipsis(string? fileName, int maxChars = 34)
    {
        if (string.IsNullOrEmpty(fileName))
        {
            return string.Empty;
        }

        if (fileName.Length <= maxChars || maxChars < 12)
        {
            return fileName;
        }

        string ext = Path.GetExtension(fileName);
        string stem = Path.GetFileNameWithoutExtension(fileName);
        if (string.IsNullOrEmpty(stem) || stem.Length <= 6)
        {
            return fileName;
        }

        string tail = string.Concat(stem.AsSpan(stem.Length - 4), ext);
        int headBudget = maxChars - 3 - tail.Length;
        if (headBudget < 6)
        {
            headBudget = 6;
        }

        if (headBudget >= stem.Length)
        {
            return fileName;
        }

        return string.Concat(stem.AsSpan(0, headBudget), "...", tail);
    }
}
