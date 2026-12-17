// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Globalization;
using Nx.UI.Core.Platform;

namespace Nx.UI.Core.Localization;

/// <summary>
/// Reflection-free localization provider supporting live switching between Vietnamese (<c>vi-VN</c>) and English (<c>en-US</c>).
/// </summary>
public sealed class NxLocalizationService
{
    private NxLocale _locale = NxLocale.Vietnamese;

    /// <summary>Raised whenever <see cref="Locale"/> changes.</summary>
    public event Action? LocaleChanged;

    /// <summary>Gets or sets the active UI locale.</summary>
    public NxLocale Locale
    {
        get => _locale;
        set
        {
            if (_locale == value)
            {
                return;
            }

            _locale = value;
            this.LocaleChanged?.Invoke();
        }
    }

    /// <summary>Toggles between Vietnamese and English.</summary>
    public void ToggleLocale()
        => this.Locale = _locale == NxLocale.Vietnamese ? NxLocale.English : NxLocale.Vietnamese;

    /// <summary>Returns localized text for the active locale.</summary>
    public string Pick(string vi, string en) => _locale == NxLocale.Vietnamese ? vi : en;

    /// <summary>Formats <paramref name="count"/> new messages pill label.</summary>
    public string FormatNewMessagesPill(int count)
        => _locale == NxLocale.Vietnamese
            ? string.Create(CultureInfo.InvariantCulture, $"{count} tin nhắn mới")
            : string.Create(CultureInfo.InvariantCulture, $"{count} new {(count == 1 ? "message" : "messages")}");

    /// <summary>Formats member count subtitle.</summary>
    public string FormatMemberCount(int count)
        => _locale == NxLocale.Vietnamese
            ? string.Create(CultureInfo.InvariantCulture, $"{count} thành viên")
            : string.Create(CultureInfo.InvariantCulture, $"{count} {(count == 1 ? "member" : "members")}");
}
