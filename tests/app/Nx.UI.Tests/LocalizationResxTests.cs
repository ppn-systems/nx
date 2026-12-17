// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Resources;
using System.Text.RegularExpressions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform;
using Xunit;

namespace Nx.UI.Tests;

public sealed partial class LocalizationResxTests
{
    [Fact]
    public void StringsResx_VietnameseAndEnglish_HaveExactKeyAndPlaceholderParity()
    {
        ResourceManager rm = new("Nx.UI.Core.Resources.Strings", typeof(LocalizationService).Assembly);
        ResourceSet? viSet = rm.GetResourceSet(CultureInfo.GetCultureInfo("vi-VN"), createIfNotExists: true, tryParents: true);
        ResourceSet? enSet = rm.GetResourceSet(CultureInfo.GetCultureInfo("en"), createIfNotExists: true, tryParents: false);

        Assert.NotNull(viSet);
        Assert.NotNull(enSet);

        Dictionary<string, string> viEntries = ReadEntries(viSet);
        Dictionary<string, string> enEntries = ReadEntries(enSet);

        Assert.NotEmpty(viEntries);
        Assert.Equal(
            new HashSet<string>(viEntries.Keys, StringComparer.Ordinal),
            new HashSet<string>(enEntries.Keys, StringComparer.Ordinal));

        foreach (KeyValuePair<string, string> kv in viEntries)
        {
            Assert.False(string.IsNullOrWhiteSpace(kv.Value), $"vi-VN resource '{kv.Key}' is empty.");
            string enVal = enEntries[kv.Key];
            Assert.False(string.IsNullOrWhiteSpace(enVal), $"en-US resource '{kv.Key}' is empty.");

            HashSet<string> viPlaceholders = ExtractPlaceholders(kv.Value);
            HashSet<string> enPlaceholders = ExtractPlaceholders(enVal);
            Assert.Equal(viPlaceholders, enPlaceholders);
        }
    }

    [Fact]
    public void LocalizationService_SetLocale_RaisesPropertyChangedAndSwitchesStrings()
    {
        LocalizationService loc = new();
        List<string?> changedProps = [];
        loc.PropertyChanged += (_, e) => changedProps.Add(e.PropertyName);

        string viTitle = loc.HeroTitle;
        loc.Locale = AppLocale.English;
        string enTitle = loc.HeroTitle;

        Assert.NotEqual(viTitle, enTitle);
        Assert.Contains(string.Empty, changedProps);
        Assert.Equal(AppLocale.English, loc.Locale);
    }

    private static Dictionary<string, string> ReadEntries(ResourceSet set)
    {
        Dictionary<string, string> result = new(StringComparer.Ordinal);
        foreach (DictionaryEntry entry in set)
        {
            if (entry.Key is string key && entry.Value is string val)
            {
                result[key] = val;
            }
        }

        return result;
    }

    private static HashSet<string> ExtractPlaceholders(string text)
    {
        HashSet<string> placeholders = new(StringComparer.Ordinal);
        foreach (Match match in PlaceholderRegex().Matches(text))
        {
            _ = placeholders.Add(match.Value);
        }

        return placeholders;
    }

    [GeneratedRegex(@"\{\d+\}")]
    private static partial Regex PlaceholderRegex();
}
