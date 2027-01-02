// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Resources;
using System.Text.RegularExpressions;
using Nx.Releases.Branding;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Platform;

namespace Nx.UI.Core.Localization;

/// <summary>
/// <c>.resx</c>-backed localization service supporting live switching between Vietnamese (<c>vi-VN</c>) and English (<c>en-US</c>).
/// Native AOT and trimming safe via <see cref="ResourceManager"/>.
/// </summary>
public sealed partial class LocalizationService : INotifyPropertyChanged
{
    private static readonly CultureInfo s_viCulture = CultureInfo.GetCultureInfo("vi-VN");
    private static readonly CultureInfo s_enCulture = CultureInfo.GetCultureInfo("en-US");

    private readonly ResourceManager _resources = new(
        "Nx.UI.Core.Resources.Strings",
        typeof(LocalizationService).Assembly);

    private AppLocale _locale = AppLocale.Vietnamese;

    /// <summary>Raised whenever <see cref="Locale"/> changes.</summary>
    public event Action? LocaleChanged;

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Gets or sets the active UI locale.</summary>
    public AppLocale Locale
    {
        get => _locale;
        set
        {
            if (_locale == value)
            {
                return;
            }

            _locale = value;
            this.PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
            this.LocaleChanged?.Invoke();
        }
    }

    /// <summary>Gets the active <see cref="CultureInfo"/>.</summary>
    public CultureInfo ActiveCulture => _locale == AppLocale.Vietnamese ? s_viCulture : s_enCulture;

    /// <summary>Toggles between Vietnamese and English.</summary>
    public void ToggleLocale()
        => this.Locale = _locale == AppLocale.Vietnamese ? AppLocale.English : AppLocale.Vietnamese;

    /// <summary>Reads a localized string by <paramref name="key"/> from <c>Strings.resx</c>.</summary>
    [SuppressMessage("Naming", "CA1716:Identifiers should not match keywords", Justification = "Matches localized string lookup convention used across ViewModels.")]
    public string Get(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return ApplyBrandName(_resources.GetString(key, this.ActiveCulture) ?? key, ClientBrand.DisplayName);
    }

    /// <summary>True when <paramref name="text"/> begins with the string of <paramref name="key"/> in either language.</summary>
    public bool StartsWithInAnyLanguage(string? text, string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        string vi = ApplyBrandName(_resources.GetString(key, s_viCulture) ?? key, ClientBrand.DisplayName);
        string en = ApplyBrandName(_resources.GetString(key, s_enCulture) ?? key, ClientBrand.DisplayName);
        return text is not null
            && (text.StartsWith(vi, StringComparison.Ordinal)
                || text.StartsWith(en, StringComparison.Ordinal));
    }

    /// <summary>Replaces standalone <c>Nx</c> references with <paramref name="brandDisplayName"/> when a custom brand is active.</summary>
    public static string ApplyBrandName(string text, string brandDisplayName)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (string.IsNullOrWhiteSpace(brandDisplayName) || string.Equals(brandDisplayName, "Nx", StringComparison.Ordinal))
        {
            return text;
        }

        return StandaloneNxPattern().Replace(text, brandDisplayName);
    }

    [GeneratedRegex(@"\bNx\b", RegexOptions.CultureInvariant)]
    private static partial Regex StandaloneNxPattern();

    /// <summary>Formats a localized template string by <paramref name="key"/> from <c>Strings.resx</c>.</summary>
    public string Format(string key, params object?[] args)
        => string.Format(this.ActiveCulture, this.Get(key), args);

    /// <summary>The one text property that formats: the limits of one add. The others are written by the build.</summary>
    public string AttachmentAddLimit => this.Format(nameof(this.AttachmentAddLimit), AttachmentBatch.MaxFiles, AttachmentBatch.MaxBytes / (1024 * 1024));

    /// <summary>Formats <paramref name="count"/> new messages pill label.</summary>
    public string FormatNewMessagesPill(int count)
        => this.Format(nameof(this.NewMessagesPillFormat), count);

    /// <summary>Formats member count subtitle.</summary>
    public string FormatMemberCount(int count)
        => count == 1
            ? this.Format(nameof(this.MemberCountSingularFormat), count)
            : this.Format(nameof(this.MemberCountFormat), count);
}
