// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;

namespace Nx.Web.ViewModels.Screens.Access;

/// <summary>
/// Permission entries listed under one heading.
/// </summary>
/// <param name="Key">Heading key, one of <see cref="PermissionCatalog.Groups"/>.</param>
/// <param name="Nodes">Node or combined entry strings of the group.</param>
public sealed record PermissionGroup(string Key, IReadOnlyList<string> Nodes)
{
    /// <summary>Gets the resource key of the heading.</summary>
    public string TitleKey => "Perm_Group_" + this.Key;

    /// <summary>Puts <paramref name="entries"/> under their headings, in catalog order; unknown ones are kept by name.</summary>
    public static List<PermissionGroup> Arrange(IEnumerable<string> entries)
    {
        System.ArgumentNullException.ThrowIfNull(entries);
        HashSet<string> wanted = new(entries, System.StringComparer.Ordinal);
        List<PermissionGroup> result = [];
        foreach (string key in PermissionCatalog.Groups)
        {
            List<string> nodes = [];
            for (int i = 0; i < PermissionCatalog.All.Count; i++)
            {
                PermissionInfo info = PermissionCatalog.All[i];
                if (info.Group == key && wanted.Contains(info.Node))
                {
                    nodes.Add(info.Node);
                }
            }

            if (key is PermissionCatalog.CombinedGroup or PermissionCatalog.OtherGroup)
            {
                foreach (string entry in wanted)
                {
                    if (PermissionCatalog.GroupOf(entry) == key)
                    {
                        nodes.Add(entry);
                    }
                }

                nodes.Sort(System.StringComparer.Ordinal);
            }

            if (nodes.Count > 0)
            {
                result.Add(new PermissionGroup(key, nodes));
            }
        }

        return result;
    }
}
