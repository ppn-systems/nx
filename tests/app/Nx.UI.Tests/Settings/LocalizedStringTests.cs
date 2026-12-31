// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Resources;
using Nx.UI.Core.Localization;
using Xunit;

namespace Nx.UI.Tests.Settings;

/// <summary>
/// A view binds a string by property name, and a name without a resource is shown as it is. The parity test compares
/// the two files with each other, so a key missing from both passes it.
/// </summary>
public sealed class LocalizedStringTests
{
    [Fact]
    public void EveryStringProperty_ResolvesInBothCultures()
    {
        ResourceManager resources = new("Nx.UI.Core.Resources.Strings", typeof(LocalizationService).Assembly);
        string[] names = [.. typeof(LocalizationService)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(static p => p.PropertyType == typeof(string) && !p.CanWrite)
            .Select(static p => p.Name)];

        List<string> missing = [];
        foreach (string culture in (string[])["vi-VN", "en-US"])
        {
            CultureInfo info = CultureInfo.GetCultureInfo(culture);
            missing.AddRange(names.Where(name => string.IsNullOrWhiteSpace(resources.GetString(name, info))).Select(name => culture + " " + name));
        }

        Assert.NotEmpty(names);
        Assert.Empty(missing);
    }
}
