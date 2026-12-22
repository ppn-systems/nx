// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;

namespace Nx.UI.ViewModels.Workspace.Conversations;

/// <summary>Localized badge text for managed organization-unit rooms.</summary>
public static class UnitBadgeFormatter
{
    /// <summary>Returns the badge text of <paramref name="kind"/>, or empty for ordinary rooms.</summary>
    public static string Format(OrganizationUnitKind kind, LocalizationService loc)
    {
        ArgumentNullException.ThrowIfNull(loc);
        return kind switch
        {
            OrganizationUnitKind.Class => loc.Get("Room_UnitBadge_Class"),
            OrganizationUnitKind.Campus => loc.Get("Room_UnitBadge_Campus"),
            OrganizationUnitKind.Team => loc.Get("Room_UnitBadge_Team"),
            OrganizationUnitKind.None => string.Empty,
            _ => string.Empty,
        };
    }
}
