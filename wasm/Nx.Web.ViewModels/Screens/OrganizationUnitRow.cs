// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;

namespace Nx.Web.ViewModels.Screens;

/// <summary>One row of the organization units table.</summary>
public sealed record OrganizationUnitRow(Guid UnitId, OrganizationUnitKind Kind, string Name, Guid RoomId, int MemberCount)
{
    /// <summary>Gets the localization key of the kind label.</summary>
    public string KindKey => KindKeyFor(this.Kind);

    /// <summary>Returns the localization key of <paramref name="kind"/>.</summary>
    public static string KindKeyFor(OrganizationUnitKind kind)
        => kind switch
        {
            OrganizationUnitKind.Class => "UnitKind_Class",
            OrganizationUnitKind.Campus => "UnitKind_Campus",
            OrganizationUnitKind.Team => "UnitKind_Team",
            OrganizationUnitKind.None => "UnitKind_Unknown",
            _ => "UnitKind_Unknown",
        };
}
