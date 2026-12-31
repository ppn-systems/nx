// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Contracts.Identity.StaffRecords;

namespace Nx.Web.ViewModels.Screens.StaffRecords.RecordFiles;

/// <summary>The rules of the files tab that need no connection: the slots, the accepted types and the names sent.</summary>
public static class StaffFileRules
{
    private static readonly Dictionary<string, string> s_typesByExtension = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = "application/pdf",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".png"] = "image/png",
        [".webp"] = "image/webp",
        [".docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
    };

    /// <summary>Gets the slots in the order shown.</summary>
    public static IReadOnlyList<StaffFileKind> Slots { get; } =
    [
        StaffFileKind.Contract, StaffFileKind.IdCardFront, StaffFileKind.IdCardBack, StaffFileKind.Degree,
        StaffFileKind.Cv, StaffFileKind.Decision, StaffFileKind.HealthCertificate, StaffFileKind.Other,
    ];

    /// <summary>Gets what a file input offers: the accepted types and their extensions.</summary>
    public static string Accept { get; } = string.Join(',', StaffFileLimits.ContentTypes.Concat(s_typesByExtension.Keys));

    /// <summary>Returns whether a slot is meant for one file: a rule of the page, not of the server.</summary>
    public static bool IsSingle(StaffFileKind kind)
        => kind is StaffFileKind.IdCardFront or StaffFileKind.IdCardBack or StaffFileKind.Cv or StaffFileKind.HealthCertificate;

    /// <summary>Returns whether files of this kind are ID pictures, which have no name.</summary>
    public static bool IsIdCard(StaffFileKind kind) => kind is StaffFileKind.IdCardFront or StaffFileKind.IdCardBack;

    /// <summary>Returns whether a file of this kind ends the removal of a record as a mistake.</summary>
    public static bool EndsRemovalAsMistake(StaffFileKind kind) => kind is StaffFileKind.Contract or StaffFileKind.Decision;

    /// <summary>Returns the slots that miss a file, in the order shown.</summary>
    public static IReadOnlyList<StaffFileKind> Missing(IEnumerable<StaffFileKind> present, StaffPaperKind paper)
    {
        HashSet<StaffFileKind> there = [.. present];
        return
        [
            .. Slots.Where(kind => kind is not (StaffFileKind.Decision or StaffFileKind.Other)
                && !(kind == StaffFileKind.IdCardBack && paper == StaffPaperKind.Passport)
                && !there.Contains(kind)),
        ];
    }

    /// <summary>Returns whether a picture of this type can be shown on the page.</summary>
    public static bool IsPicture(string contentType)
    {
        ArgumentNullException.ThrowIfNull(contentType);
        return contentType.StartsWith("image/", StringComparison.Ordinal);
    }

    /// <summary>
    /// Returns the accepted type of a chosen file, taken from its extension when the browser names none or another one;
    /// null when the file is of no accepted type.
    /// </summary>
    public static string? TypeOf(string name, string browserType)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(browserType);
        if (StaffFileLimits.ContentTypes.Contains(browserType, StringComparer.OrdinalIgnoreCase))
        {
            return browserType.ToLowerInvariant();
        }

        int dot = name.LastIndexOf('.');
        return dot >= 0 && s_typesByExtension.TryGetValue(name[dot..], out string? type) ? type : null;
    }

    /// <summary>
    /// The name as it is sent: without control characters, and cut to the longest name with its extension kept, never
    /// inside a surrogate pair. Empty when nothing is left.
    /// </summary>
    public static string CleanName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        string clean = string.Concat(name.Where(static c => !char.IsControl(c))).Trim();
        if (clean.Length <= StaffFileLimits.MaxName)
        {
            return clean;
        }

        int dot = clean.LastIndexOf('.');
        string extension = dot > 0 && clean.Length - dot <= 16 ? clean[dot..] : string.Empty;
        int keep = StaffFileLimits.MaxName - extension.Length;
        if (char.IsHighSurrogate(clean[keep - 1]))
        {
            keep--;
        }

        return clean[..keep].TrimEnd() + extension;
    }
}
