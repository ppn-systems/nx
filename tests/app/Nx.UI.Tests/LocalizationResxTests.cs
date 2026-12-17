// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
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

    [Fact]
    public void NoAxamlViews_ContainHardcodedVietnameseText()
    {
        string repoRoot = FindRepoRoot();
        string componentsDir = Path.Combine(repoRoot, "ui", "Nx.UI.Components");
        List<string> violations = [];

        foreach (string file in Directory.EnumerateFiles(componentsDir, "*.axaml", SearchOption.AllDirectories))
        {
            string normalized = file.Replace('\\', '/');
            if (normalized.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                || normalized.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string content = XmlCommentRegex().Replace(File.ReadAllText(file), string.Empty);
            if (VietnameseDiacriticRegex().IsMatch(content))
            {
                violations.Add(Path.GetRelativePath(repoRoot, file).Replace('\\', '/'));
            }
        }

        Assert.True(
            violations.Count == 0,
            $"AXAML files must bind to .resx-backed properties instead of hardcoded Vietnamese text:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    [Fact]
    public void NoViewModelsComponentsOrShell_ContainHardcodedVietnameseStrings()
    {
        string repoRoot = FindRepoRoot();
        string[] targetDirs =
        [
            Path.Combine(repoRoot, "ui", "Nx.UI.ViewModels"),
            Path.Combine(repoRoot, "ui", "Nx.UI.Components"),
            Path.Combine(repoRoot, "ui", "Nx.UI.Core", "Text"),
            Path.Combine(repoRoot, "ui", "Nx.UI.Core", "Localization"),
            Path.Combine(repoRoot, "app", "Nx.Shell"),
        ];

        List<string> violations = [];
        foreach (string dir in targetDirs)
        {
            foreach (string file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                string normalized = file.Replace('\\', '/');
                if (normalized.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    || normalized.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
                    || normalized.EndsWith("/VietnameseTextFolder.cs", StringComparison.Ordinal))
                {
                    continue;
                }

                if (VietnameseDiacriticRegex().IsMatch(File.ReadAllText(file)))
                {
                    violations.Add(Path.GetRelativePath(repoRoot, file).Replace('\\', '/'));
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            $"UI C# files must read localized text from .resx instead of hardcoded Vietnamese strings:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Directory.Packages.props")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate repository root.");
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

    [GeneratedRegex(@"<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex XmlCommentRegex();

    [GeneratedRegex(@"[àáảãạăắằẳẵặâấầẩẫậèéẻẽẹêếềểễệìíỉĩịòóỏõọôốồổỗộơớờởỡợùúủũụưứừửữựỳýỷỹỵđÀÁẢÃẠĂẮẰẲẴẶÂẤẦẨẪẬÈÉẺẼẸÊẾỀỂỄỆÌÍỈĨỊÒÓỎÕỌÔỐỒỔỖỘƠỚỜỞỠỢÙÚỦŨỤƯỨỪỬỮỰỲÝỶỸỴĐ]")]
    private static partial Regex VietnameseDiacriticRegex();
}
