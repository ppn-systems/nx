// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// Form fields of the create/edit custom role dialog.
/// </summary>
public sealed class RoleDraft
{
    /// <summary>Gets or sets the slug (read-only when editing an existing role).</summary>
    public string Slug { get; set; } = string.Empty;

    /// <summary>Gets or sets the display name.</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Gets or sets the priority (anti-escalation rank).</summary>
    public short Priority { get; set; } = 10;

    /// <summary>Gets a value indicating whether an existing role is being edited.</summary>
    public bool IsEdit { get; set; }

    /// <summary>Gets the ticked permission nodes.</summary>
    public HashSet<string> Permissions { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the ticked inherited role slugs.</summary>
    public HashSet<string> Inherits { get; } = new(StringComparer.Ordinal);
}
