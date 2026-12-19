// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Text;
using Nx.Contracts.Common;
using Nx.Domain.Chat;

namespace Nx.Domain.Identity;

/// <summary>Pure rules for organization units and their managed rooms.</summary>
public static class OrgUnitRules
{
    /// <summary>Maximum number of members assigned to one unit.</summary>
    public const int MaxAssignedMembers = 5000;

    private const string ManagedSourcePrefix = "org_unit:";
    private const string ManagedSourceClass = "org_unit:class";
    private const string ManagedSourceCampus = "org_unit:campus";
    private const string ManagedSourceTeam = "org_unit:team";

    /// <summary>Trims and collapses internal whitespace; returns <see langword="null"/> when empty or longer than <see cref="ChatDomainPolicy.MaxRoomNameLength"/>.</summary>
    public static string? NormalizeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        StringBuilder builder = new(name.Length);
        bool pendingSpace = false;
        foreach (char c in name)
        {
            if (char.IsWhiteSpace(c))
            {
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                _ = builder.Append(' ');
                pendingSpace = false;
            }

            _ = builder.Append(c);
        }

        if (builder.Length == 0 || builder.Length > ChatDomainPolicy.MaxRoomNameLength)
        {
            return null;
        }

        return builder.ToString();
    }

    /// <summary>Returns true when <paramref name="kind"/> is a creatable unit kind.</summary>
    public static bool IsValidKind(OrgUnitKind kind) => kind is OrgUnitKind.Class or OrgUnitKind.Campus or OrgUnitKind.Team;

    /// <summary>Returns the <c>room.managed_source</c> value for <paramref name="kind"/>.</summary>
    public static string ManagedSourceFor(OrgUnitKind kind) => kind switch
    {
        OrgUnitKind.Class => ManagedSourceClass,
        OrgUnitKind.Campus => ManagedSourceCampus,
        OrgUnitKind.Team => ManagedSourceTeam,
        OrgUnitKind.None => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a creatable organization unit kind."),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a creatable organization unit kind."),
    };

    /// <summary>Returns the unit kind encoded in a managed source, or <see cref="OrgUnitKind.None"/>.</summary>
    public static OrgUnitKind KindFromManagedSource(string? managedSource) => managedSource switch
    {
        ManagedSourceClass => OrgUnitKind.Class,
        ManagedSourceCampus => OrgUnitKind.Campus,
        ManagedSourceTeam => OrgUnitKind.Team,
        _ => OrgUnitKind.None,
    };

    /// <summary>Returns true when <paramref name="managedSource"/> denotes an organization unit room.</summary>
    public static bool IsOrgUnitSource(string? managedSource)
        => managedSource is not null && managedSource.StartsWith(ManagedSourcePrefix, StringComparison.Ordinal);
}
