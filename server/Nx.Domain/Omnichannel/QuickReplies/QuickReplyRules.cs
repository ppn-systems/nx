// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;

namespace Nx.Domain.Omnichannel.QuickReplies;

/// <summary>
/// Pure validation rules for quick-reply templates and shortcuts.
/// </summary>
public static class QuickReplyRules
{
    /// <summary>Variable replaced by the contact display name.</summary>
    public const string ContactName = "{{contact.name}}";

    /// <summary>Variable replaced by the last word of the contact display name.</summary>
    public const string ContactFirstName = "{{contact.first_name}}";

    /// <summary>Variable replaced by the sending agent's display name.</summary>
    public const string AgentName = "{{agent.name}}";

    /// <summary>Variable replaced by the channel account display name.</summary>
    public const string AccountName = "{{account.name}}";

    /// <summary>Minimum shortcut length.</summary>
    public const int ShortcutMinLength = 1;

    /// <summary>Maximum shortcut length.</summary>
    public const int ShortcutMaxLength = 32;

    /// <summary>Maximum body length in characters.</summary>
    public const int BodyMaxLength = 4000;

    /// <summary>Maximum attachments per quick reply.</summary>
    public const int MaxAttachments = 5;

    /// <summary>
    /// Checks that every complete <c>{{…}}</c> token in <paramref name="body"/> is a known variable.
    /// Unbalanced braces are not tokens and are ignored.
    /// </summary>
    /// <param name="body">Template body.</param>
    /// <param name="unknownVariable">The first unknown token, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when no unknown variable is present.</returns>
    public static bool TryValidate(string body, out string? unknownVariable)
    {
        ArgumentNullException.ThrowIfNull(body);

        int index = 0;
        while (index < body.Length)
        {
            int start = body.IndexOf("{{", index, StringComparison.Ordinal);
            if (start < 0)
            {
                break;
            }

            int end = body.IndexOf("}}", start + 2, StringComparison.Ordinal);
            if (end < 0)
            {
                break;
            }

            start = body.LastIndexOf("{{", end - 1, StringComparison.Ordinal);

            string token = body[start..(end + 2)];
            if (!IsKnown(token))
            {
                unknownVariable = token;
                return false;
            }

            index = end + 2;
        }

        unknownVariable = null;
        return true;
    }

    /// <summary>Folds a shortcut (trim, strip a leading slash, lower-case invariant).</summary>
    /// <param name="shortcut">Raw shortcut.</param>
    /// <returns>The folded shortcut.</returns>
    public static string FoldShortcut(string? shortcut)
    {
        string value = (shortcut ?? string.Empty).Trim();
        if (value.StartsWith('/'))
        {
            value = value[1..];
        }

        return value.ToLowerInvariant();
    }

    /// <summary>Checks that a shortcut is 1–32 characters of <c>[a-z0-9_-]</c> after folding.</summary>
    /// <param name="shortcut">Raw shortcut.</param>
    /// <returns><see langword="true"/> when valid.</returns>
    public static bool IsValidShortcut(string? shortcut)
    {
        string folded = FoldShortcut(shortcut);
        if (folded.Length is < ShortcutMinLength or > ShortcutMaxLength)
        {
            return false;
        }

        foreach (char c in folded)
        {
            bool ok = c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_' or '-';
            if (!ok)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Checks that a stored object may be attached to a quick reply: a committed image that is not omni-media; a new
    /// attachment must be the caller's own roomless chat upload, while ids already on the stored reply are exempt.
    /// </summary>
    /// <param name="stored">The stored object.</param>
    /// <param name="caller">The calling member.</param>
    /// <param name="alreadyAttached">Whether the object is already attached to the stored reply.</param>
    /// <returns><see langword="true"/> when attachable.</returns>
    public static bool IsAttachableStoredObject(StorageObjectRecord stored, MemberId caller, bool alreadyAttached)
    {
        ArgumentNullException.ThrowIfNull(stored);

        if (stored.Purpose == StorageObjectPurpose.OmniMedia
            || stored.Status != StorageObjectStatus.Committed
            || !stored.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return alreadyAttached
            || (stored.Purpose == StorageObjectPurpose.ChatAttachment && stored.RoomId is null && stored.UploaderId == caller);
    }

    private static bool IsKnown(string token) =>
        token is ContactName or ContactFirstName or AgentName or AccountName;
}
