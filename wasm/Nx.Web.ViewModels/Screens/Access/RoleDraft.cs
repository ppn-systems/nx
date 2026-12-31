// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Roles.C2S;

namespace Nx.Web.ViewModels.Screens.Access;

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

    /// <summary>The rank of a role whose holders do not manage other accounts, unless the maker's own is lower.</summary>
    public const short OrdinaryRank = 10;

    private string _slug = string.Empty;

    /// <summary>
    /// Gets or sets the slug (read-only when editing an existing role). A code set here is kept; while none is, the
    /// code of a new role follows its name.
    /// </summary>
    public string Slug
    {
        get => _slug;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _slug = value;
            this.IsSlugTyped = value.Length > 0;
        }
    }

    /// <summary>Gets a value indicating whether the code was written by the member, not made from the name.</summary>
    public bool IsSlugTyped { get; private set; }

    /// <summary>Gets or sets a value indicating whether the code field must be brought into sight.</summary>
    public bool ShowsCode { get; set; }

    internal void SetAutoSlug(string slug) => _slug = slug;

    /// <summary>Gets or sets the display name.</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Gets or sets the priority (anti-escalation rank).</summary>
    public short Priority { get; set; } = OrdinaryRank;

    /// <summary>Gets a value indicating whether holders of this role may be given the management of other accounts.</summary>
    public bool ManagesAccounts => this.Priority >= PermissionCatalog.AdminPriority;

    // What the draft held when it was opened, to tell whether leaving loses anything.
    internal string Opened { get; set; } = string.Empty;

    internal string Content() => string.Join('\n',
        this.DisplayName,
        this.Priority.ToString(System.Globalization.CultureInfo.InvariantCulture),
        this.IsSlugTyped ? this.Slug : string.Empty,
        string.Join(' ', this.Permissions.Order(StringComparer.Ordinal)),
        string.Join(' ', this.Inherits.Order(StringComparer.Ordinal)));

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
