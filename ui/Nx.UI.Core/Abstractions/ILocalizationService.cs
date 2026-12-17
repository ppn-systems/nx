// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Nx.UI.Core.Platform;

namespace Nx.UI.Core.Abstractions;

/// <summary>
/// Localization service abstraction supporting live switching between supported UI locales.
/// </summary>
public interface ILocalizationService : INotifyPropertyChanged
{
    /// <summary>Raised whenever <see cref="Locale"/> changes.</summary>
    event Action? LocaleChanged;

    /// <summary>Gets or sets the active UI locale.</summary>
    AppLocale Locale { get; set; }

    /// <summary>Gets the active <see cref="CultureInfo"/>.</summary>
    CultureInfo ActiveCulture { get; }

    /// <summary>Toggles between supported locales.</summary>
    void ToggleLocale();

    /// <summary>Reads a localized string by <paramref name="key"/>.</summary>
    [SuppressMessage("Naming", "CA1716:Identifiers should not match keywords", Justification = "Matches localized string lookup convention used across ViewModels.")]
    string Get(string key);

    /// <summary>Formats a localized template string by <paramref name="key"/>.</summary>
    string Format(string key, params object?[] args);
}
