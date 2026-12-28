// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Extensions.Localization;

namespace Nx.Web.Services;

internal sealed class BrandedStringLocalizer(IStringLocalizer inner, PortalBrand brand) : IStringLocalizer<Strings>
{
    public LocalizedString this[string name]
    {
        get
        {
            LocalizedString raw = inner[name];
            return this.Transform(name, raw);
        }
    }

    public LocalizedString this[string name, params object[] arguments]
    {
        get
        {
            LocalizedString raw = inner[name, arguments];
            return this.Transform(name, raw);
        }
    }

    public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures)
    {
        foreach (LocalizedString item in inner.GetAllStrings(includeParentCultures))
        {
            yield return this.Transform(item.Name, item);
        }
    }

    private LocalizedString Transform(string key, LocalizedString raw)
    {
        if (raw.ResourceNotFound || brand.IsDefault)
        {
            return raw;
        }

        bool isEnglish = string.Equals(
            CultureInfo.CurrentUICulture.TwoLetterISOLanguageName,
            "en",
            StringComparison.OrdinalIgnoreCase);
        string branded = brand.ApplyTo(key, raw.Value, isEnglish);
        return string.Equals(branded, raw.Value, StringComparison.Ordinal)
            ? raw
            : new LocalizedString(raw.Name, branded, resourceNotFound: false, raw.SearchedLocation);
    }
}
