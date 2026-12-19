// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>Localized badge text for managed organization-unit rooms.</summary>
public static class UnitBadgeFormatter
{
    /// <summary>Returns the badge text of <paramref name="kind"/>, or empty for ordinary rooms.</summary>
    public static string Format(OrgUnitKind kind, LocalizationService loc)
    {
        ArgumentNullException.ThrowIfNull(loc);
        return kind switch
        {
            OrgUnitKind.Class => loc.Get("Room_UnitBadge_Class"),
            OrgUnitKind.Campus => loc.Get("Room_UnitBadge_Campus"),
            OrgUnitKind.Team => loc.Get("Room_UnitBadge_Team"),
            OrgUnitKind.None => string.Empty,
            _ => string.Empty,
        };
    }
}
