// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.IO;
using System.Text;

namespace Nx.Satellites.Media;

/// <summary>Builds the file name a connector hands to a provider: a sanitised stem plus an extension forced from the sniffed type.</summary>
public static class MediaFileName
{
    private const int MaxStemLength = 100;

    /// <summary>
    /// Returns the sanitised stem of <paramref name="storedName"/> with an extension chosen from <paramref name="sniffedContentType"/>,
    /// never from the stored name. With <paramref name="asciiOnly"/> every stem character outside <c>[A-Za-z0-9._-]</c> becomes <c>_</c>.
    /// </summary>
    public static string WithSniffedExtension(string? storedName, string sniffedContentType, bool asciiOnly = false)
    {
        // Both separators are stripped on every OS so a Windows-style path cannot leak into the stem.
        string name = (storedName ?? string.Empty).Replace('\\', '/');
        string stem = Path.GetFileNameWithoutExtension(Path.GetFileName(name));
        if (asciiOnly)
        {
            stem = Sanitise(stem);
        }

        if (stem.Length == 0)
        {
            stem = "file";
        }
        else if (stem.Length > MaxStemLength)
        {
            stem = stem[..MaxStemLength];
        }

        string extension = sniffedContentType switch
        {
            "image/jpeg" => ".jpg",
            "image/png" => ".png",
            "image/gif" => ".gif",
            "image/webp" => ".webp",
            "application/pdf" => ".pdf",
            _ => string.Empty,
        };
        return stem + extension;
    }

    /// <summary>Returns the default file name for a sniffed <paramref name="contentType"/> (<c>file.bin</c> when unknown).</summary>
    public static string DefaultFor(string contentType)
        => contentType switch
        {
            "image/jpeg" => "image.jpg",
            "image/png" => "image.png",
            "image/gif" => "image.gif",
            "image/webp" => "image.webp",
            "video/mp4" => "video.mp4",
            "video/quicktime" => "video.mov",
            "video/webm" => "video.webm",
            "audio/mp4" => "audio.m4a",
            "audio/mpeg" => "audio.mp3",
            "audio/ogg" => "audio.ogg",
            "audio/aac" => "audio.aac",
            "audio/wav" => "audio.wav",
            "application/pdf" => "file.pdf",
            _ => "file.bin",
        };

    private static string Sanitise(string stem)
    {
        StringBuilder builder = new(stem.Length);
        bool anyKept = false;
        foreach (char c in stem)
        {
            bool keep = c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '.' or '_' or '-';
            _ = builder.Append(keep ? c : '_');
            anyKept |= keep;
        }

        return anyKept ? builder.ToString() : string.Empty;
    }
}
