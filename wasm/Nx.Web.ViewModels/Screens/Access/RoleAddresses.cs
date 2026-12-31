// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Web.ViewModels.Screens.Access;

/// <summary>The addresses of the page of one role. They hold the role's code, never a name.</summary>
public static class RoleAddresses
{
    /// <summary>Making a role.</summary>
    public const string New = "roles/new";

    /// <summary>Reading or changing a role.</summary>
    public static string Of(string slug) => "roles/role/" + Uri.EscapeDataString(slug);

    /// <summary>Making a role that starts from another.</summary>
    public static string Copy(string slug) => New + "/" + Uri.EscapeDataString(slug);
}
