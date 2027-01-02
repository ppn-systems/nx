// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Globalization;
using Microsoft.Extensions.Localization;
using Nx.Web.ViewModels.Screens.StaffRecords;

namespace Nx.Web.Components.StaffRecords;

/// <summary>Where the words of a refused form stand: under the field they are about, else above the buttons.</summary>
public static class StaffErrorText
{
    /// <summary>Returns the words for the field with <paramref name="id"/>, or null when they are not about it.</summary>
    public static string? For(StaffRecordScreen screen, IStringLocalizer<Strings> words, string id)
        => screen?.ErrorFieldId == id && words is not null ? Read(screen, words) : null;

    /// <summary>Returns the words that are about no single field, or null.</summary>
    public static string? ForForm(StaffRecordScreen screen, IStringLocalizer<Strings> words)
        => screen is { ErrorFieldId: null } && words is not null ? Read(screen, words) : null;

    private static string? Read(StaffRecordScreen screen, IStringLocalizer<Strings> words)
        => screen.SignIn is { ErrorKey: { } key } form ? string.Format(CultureInfo.CurrentCulture, words[key].Value, form.MinPasswordLength)
            : screen.ActionErrorKey is { } action ? words[action].Value
            : null;
}
