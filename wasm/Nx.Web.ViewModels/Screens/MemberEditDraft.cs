// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// Form fields of the "Sửa" dialog.
/// </summary>
public sealed class MemberEditDraft
{
    /// <summary>Gets or sets the display name.</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Gets or sets the email.</summary>
    public string Email { get; set; } = string.Empty;
}
