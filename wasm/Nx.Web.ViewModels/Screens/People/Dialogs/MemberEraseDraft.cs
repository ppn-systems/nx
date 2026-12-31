// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Web.ViewModels.Screens.People.Dialogs;

/// <summary>
/// Typed-confirmation state of the erase-member dialog. The admin must type the member's e-mail (or the display name when
/// the member has no e-mail) exactly, ignoring case and surrounding spaces. The typed text is never kept after the call.
/// </summary>
public sealed class MemberEraseDraft
{
    /// <summary>Initializes the draft for a member whose e-mail (or fallback name) is <paramref name="expected"/>.</summary>
    public MemberEraseDraft(string expected) => this.Expected = expected ?? string.Empty;

    /// <summary>Gets the text the admin has to type.</summary>
    public string Expected { get; }

    /// <summary>Gets or sets the text typed by the admin.</summary>
    public string Confirmation { get; set; } = string.Empty;

    /// <summary>Gets a value indicating whether the typed text matches the expected text (trimmed, case-insensitive).</summary>
    public bool IsConfirmed => this.Expected.Length > 0
        && string.Equals(this.Confirmation.Trim(), this.Expected.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>Drops the typed text.</summary>
    public void Clear() => this.Confirmation = string.Empty;
}
