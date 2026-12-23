// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Roles.C2S;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// Form fields of the create/edit custom role dialog.
/// </summary>
public sealed class RoleDraft
{
    /// <summary>Service limit of the slug; used as <c>maxlength</c>.</summary>
    public const int MaxSlugLength = UpsertOrganizationRole.MaxSlug - WireBounds.TextSlack;

    /// <summary>Service limit of the display name; used as <c>maxlength</c>.</summary>
    public const int MaxDisplayNameLength = UpsertOrganizationRole.MaxDisplayName - WireBounds.TextSlack;

    /// <summary>Maximum permission nodes of one role.</summary>
    public const int MaxPermissions = UpsertOrganizationRole.MaxPermissions;

    /// <summary>Maximum inherited roles of one role.</summary>
    public const int MaxInherits = UpsertOrganizationRole.MaxInherits;

    /// <summary>Gets or sets the slug (read-only when editing an existing role).</summary>
    public string Slug { get; set; } = string.Empty;

    /// <summary>Gets or sets the display name.</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Gets or sets the priority (anti-escalation rank).</summary>
    public short Priority { get; set; } = 10;

    /// <summary>Gets a value indicating whether an existing role is being edited.</summary>
    public bool IsEdit { get; set; }

    /// <summary>Gets or sets the role as it was when the editor opened on it, or null for a new role.</summary>
    public OrganizationRoleDefinitionWire? Original { get; set; }

    /// <summary>Gets a value indicating whether the draft was started from another role.</summary>
    public bool IsCopy => this.CopiedFrom is not null;

    /// <summary>Gets or sets the display name of the role this draft was copied from, or null.</summary>
    public OrganizationRoleDefinitionWire? CopiedFrom { get; set; }

    /// <summary>Gets the permissions of the copied role that were left out.</summary>
    public List<OmittedGrant> Omitted { get; } = [];

    /// <summary>Gets or sets a value indicating whether the summary of the changes is shown, ready to be confirmed.</summary>
    public bool IsReviewing { get; set; }

    /// <summary>Gets or sets the search text of the permission list.</summary>
    public string Search { get; set; } = string.Empty;

    /// <summary>Gets the ticked permission nodes.</summary>
    public HashSet<string> Permissions { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the ticked inherited role slugs.</summary>
    public HashSet<string> Inherits { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets a value indicating whether another permission can still be ticked.</summary>
    public bool CanAddPermission => this.Permissions.Count < MaxPermissions;

    /// <summary>Gets a value indicating whether another inherited role can still be ticked.</summary>
    public bool CanAddInherit => this.Inherits.Count < MaxInherits;

    /// <summary>Gets a value indicating whether every bounded field is within its wire bound (Save is blocked otherwise).</summary>
    public bool IsWithinLimits
        => this.Permissions.Count <= MaxPermissions
        && this.Inherits.Count <= MaxInherits
        && this.Slug.Trim().Length <= MaxSlugLength
        && this.DisplayName.Trim().Length <= MaxDisplayNameLength;
}
