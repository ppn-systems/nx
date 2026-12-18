// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// Form fields of the "Thêm thành viên" dialog.
/// </summary>
public sealed class ProvisionDraft
{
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
}
