// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.IO;
using Nx.Contracts.Chat.Messages;

namespace Nx.Contracts.Chat.Rooms;

/// <summary>
/// How the last message of a room becomes a preview. The server applies it to the room list and the client to a pushed
/// message, so both show the same text.
/// </summary>
public static class RoomPreviewRules
{
    /// <summary>Longest preview text, in UTF-16 code units (at most three UTF-8 bytes each).</summary>
    public const int MaxPreviewLength = 100;

    /// <summary>
    /// Cuts <paramref name="text"/> to <see cref="MaxPreviewLength"/> between two text elements, so that a letter with
    /// its combining marks, a surrogate pair or an emoji sequence is kept whole or left out.
    /// </summary>
    /// <param name="text">The message body.</param>
    /// <returns>The text itself when it is short enough.</returns>
    public static string Cut(string? text)
    {
        if (text is null)
        {
            return string.Empty;
        }

        if (text.Length <= MaxPreviewLength)
        {
            return text;
        }

        int length = 0;
        while (true)
        {
            int next = StringInfo.GetNextTextElementLength(text.AsSpan(length));
            if (next == 0 || length + next > MaxPreviewLength)
            {
                return text[..length];
            }

            length += next;
        }
    }

    /// <summary>
    /// Whether <paramref name="body"/> is text that was made from the name of the attached file and not written by a
    /// member: the name itself, or words that end in the name in brackets.
    /// </summary>
    /// <param name="body">The message body.</param>
    /// <param name="fileName">Original file name.</param>
    public static bool IsGeneratedAttachmentText(string? body, string? fileName)
    {
        if (string.IsNullOrEmpty(body) || string.IsNullOrEmpty(fileName))
        {
            return false;
        }

        string trimmed = body.Trim();
        return string.Equals(trimmed, fileName, StringComparison.OrdinalIgnoreCase)
            || trimmed.EndsWith("(" + fileName + ")", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>What the removal of a file of this content type takes away.</summary>
    /// <param name="contentType">MIME content type.</param>
    /// <returns>Never <see cref="RemovedFileKind.None"/>.</returns>
    public static RemovedFileKind KindOfRemoved(string? contentType)
        => contentType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true ? RemovedFileKind.Picture : RemovedFileKind.File;

    /// <summary>The kind of an attachment, from its content type and file name.</summary>
    /// <param name="contentType">MIME content type.</param>
    /// <param name="fileName">Original file name.</param>
    /// <returns>Never <see cref="LastMessageAttachmentKind.None"/>: the caller knows there is an attachment.</returns>
    public static LastMessageAttachmentKind KindOfAttachment(string? contentType, string? fileName)
    {
        if (contentType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true)
        {
            return LastMessageAttachmentKind.Image;
        }

        return IsVideo(contentType, fileName) ? LastMessageAttachmentKind.Video : LastMessageAttachmentKind.File;
    }

    /// <summary>True for <c>video/*</c> content types and for <c>.mp4</c>, <c>.mov</c>, <c>.webm</c> and <c>.mkv</c> file names.</summary>
    /// <param name="contentType">MIME content type.</param>
    /// <param name="fileName">Original file name.</param>
    public static bool IsVideo(string? contentType, string? fileName)
    {
        if (contentType?.StartsWith("video/", StringComparison.OrdinalIgnoreCase) == true)
        {
            return true;
        }

        string extension = Path.GetExtension(fileName ?? string.Empty);
        return extension.Equals(".mp4", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".mov", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".webm", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".mkv", StringComparison.OrdinalIgnoreCase);
    }
}
