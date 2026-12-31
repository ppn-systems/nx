// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Web.ViewModels.Screens.Access;

/// <summary>One permission node the portal can describe.</summary>
/// <param name="Node">The node as the server writes it.</param>
/// <param name="Group">Heading it is listed under.</param>
/// <param name="Sensitive">Exposes other people's private data or does something that cannot be undone.</param>
/// <param name="ExplicitOnly">Never covered by a combined entry; it is granted only by naming it.</param>
/// <param name="NeedsAdminRank">The server also asks for a role of priority <see cref="PermissionCatalog.AdminPriority"/> or higher.</param>
public sealed record PermissionInfo(string Node, string Group, bool Sensitive = false, bool ExplicitOnly = false, bool NeedsAdminRank = false)
{
    /// <summary>Gets the resource key of the name.</summary>
    public string NameKey => "Perm_Name_" + this.Node.Replace('.', '_');

    /// <summary>Gets the resource key of the sentence on what it allows.</summary>
    public string TextKey => "Perm_Text_" + this.Node.Replace('.', '_');

    /// <summary>Gets the resource key of why it needs care, or null.</summary>
    public string? RiskKey => this.Sensitive ? "Perm_Risk_" + this.Node.Replace('.', '_') : null;
}
