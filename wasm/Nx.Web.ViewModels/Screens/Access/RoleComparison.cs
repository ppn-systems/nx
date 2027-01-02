// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Contracts.Identity.Roles;

namespace Nx.Web.ViewModels.Screens.Access;

/// <summary>State of the comparison of the <c>/roles</c> page: roles as columns, permissions as rows.</summary>
public sealed class RoleComparison
{
    private readonly Func<IReadOnlyList<OrganizationRoleDefinitionWire>> _roles;
    private HashSet<string>? _shown;

    internal RoleComparison(Func<IReadOnlyList<OrganizationRoleDefinitionWire>> roles) => _roles = roles;

    /// <summary>Gets or sets a value indicating whether rows on which every shown role agrees are left out.</summary>
    public bool OnlyDifferences { get; set; }

    /// <summary>How many roles stand side by side before any was chosen.</summary>
    public const int ColumnsAtFirst = 3;

    /// <summary>
    /// Gets the roles shown as columns: the ones chosen, and before any choice the first
    /// <see cref="ColumnsAtFirst"/> but the owner's, which holds everything and so tells nothing apart.
    /// </summary>
    public IReadOnlyList<OrganizationRoleDefinitionWire> Columns => [.. _roles().Where(r => this.IsShown(r.Slug))];

    /// <summary>Returns whether the role is one of the columns.</summary>
    public bool IsShown(string slug) => (_shown ?? this.Start()).Contains(slug);

    /// <summary>Shows or hides the column of one role.</summary>
    public void Show(string slug, bool shown)
    {
        _shown ??= this.Start();
        if (shown)
        {
            _ = _shown.Add(slug);
        }
        else
        {
            _ = _shown.Remove(slug);
        }
    }

    /// <summary>
    /// Builds the rows: every known permission plus any other one a shown role holds. "Differences" means that not every
    /// shown role holds the permission the same way (not at all, itself, or inherited).
    /// </summary>
    public List<ComparisonGroup> Rows()
    {
        IReadOnlyList<OrganizationRoleDefinitionWire> all = _roles();
        IReadOnlyDictionary<string, PermissionSource>[] columns =
            [.. this.Columns.Select(r => RoleCompiler.Effective(r, all))];
        IEnumerable<string> nodes = PermissionCatalog.All.Select(static p => p.Node).Concat(columns.SelectMany(static c => c.Keys));

        List<ComparisonGroup> result = [];
        foreach (PermissionGroup group in PermissionGroup.Arrange(nodes))
        {
            List<ComparisonRow> rows = [];
            foreach (string node in group.Nodes)
            {
                ComparisonCell[] cells =
                [
                    .. columns.Select(c => !c.TryGetValue(node, out PermissionSource? held) ? ComparisonCell.None
                        : held.Own ? ComparisonCell.Own : ComparisonCell.Inherited),
                ];
                if (!this.OnlyDifferences || cells.Distinct().Count() > 1)
                {
                    rows.Add(new ComparisonRow(node, cells));
                }
            }

            if (rows.Count > 0)
            {
                result.Add(new ComparisonGroup(group.Key, rows));
            }
        }

        return result;
    }

    private HashSet<string> Start()
        => new(
            _roles().Where(static r => !string.Equals(r.Slug, "owner", StringComparison.Ordinal)).Take(ColumnsAtFirst).Select(static r => r.Slug),
            StringComparer.Ordinal);
}
