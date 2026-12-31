// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Globalization;
using Microsoft.Extensions.Localization;
using Nx.Web.ViewModels.Screens.Access;

namespace Nx.Web.Components.Access;

/// <summary>The words for a permission entry. One the portal does not know keeps its raw name.</summary>
internal static class PermissionText
{
    public static string Name(IStringLocalizer<Strings> l, string entry)
        => PermissionCatalog.Find(entry) is { } info ? l[info.NameKey].Value
            : entry == PermissionCatalog.Everything ? l["Perm_Name_All"].Value
            : PermissionCatalog.IsCombined(entry) ? string.Format(CultureInfo.CurrentCulture, l["Perm_Name_Prefix"].Value, entry)
            : entry;

    public static string Text(IStringLocalizer<Strings> l, string entry)
        => PermissionCatalog.Find(entry) is { } info ? l[info.TextKey].Value
            : entry == PermissionCatalog.Everything ? l["Perm_Text_All"].Value
            : PermissionCatalog.IsCombined(entry) ? l["Perm_Text_Prefix"].Value
            : l["Perm_Text_Unknown"].Value;
}
