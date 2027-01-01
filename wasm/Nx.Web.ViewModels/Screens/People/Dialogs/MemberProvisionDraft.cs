// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Identity.Members.C2S;

namespace Nx.Web.ViewModels.Screens.People.Dialogs;

/// <summary>
/// Form fields of the "Thêm thành viên" dialog.
/// </summary>
public sealed class MemberProvisionDraft
{
    /// <summary>Service limit of the e-mail (wire bound minus <see cref="WireBounds.TextSlack"/>); used as <c>maxlength</c>.</summary>
    public const int MaxEmailLength = ProvisionMember.MaxEmail - WireBounds.TextSlack;

    /// <summary>Service limit of the display name; used as <c>maxlength</c>.</summary>
    public const int MaxDisplayNameLength = ProvisionMember.MaxDisplayName - WireBounds.TextSlack;

    /// <summary>Service limit of the initial password; used as <c>maxlength</c>.</summary>
    public const int MaxPasswordLength = ProvisionMember.MaxInitialPassword;

    /// <summary>Maximum role grants carried by one request.</summary>
    public const int MaxRoleGrants = ProvisionMember.MaxRoleGrants;

    /// <summary>Gets or sets the display name.</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Gets or sets the email.</summary>
    public string Email { get; set; } = string.Empty;

    /// <summary>Gets or sets the initial password; cleared right after the request is sent.</summary>
    public string InitialPassword { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the member must change the password at first sign-in (default on).</summary>
    public bool MustChangePassword { get; set; } = true;

    /// <summary>Gets the ticked role slugs.</summary>
    public HashSet<string> RoleSlugs { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets a value indicating whether another role can still be ticked.</summary>
    public bool CanAddRole => this.RoleSlugs.Count < MaxRoleGrants;
}
