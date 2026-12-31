// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Common.Wire;
using Nx.Contracts.Identity.Members.C2S;

namespace Nx.Web.ViewModels.Screens.People.Dialogs;

/// <summary>
/// Form fields of the "Sửa" dialog.
/// </summary>
public sealed class MemberEditDraft
{
    /// <summary>Service limit of the display name; used as <c>maxlength</c>.</summary>
    public const int MaxDisplayNameLength = UpdateMemberByAdmin.MaxDisplayName - WireBounds.TextSlack;

    /// <summary>Service limit of the e-mail; used as <c>maxlength</c>.</summary>
    public const int MaxEmailLength = UpdateMemberByAdmin.MaxEmail - WireBounds.TextSlack;

    /// <summary>Gets or sets the display name.</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Gets or sets the email.</summary>
    public string Email { get; set; } = string.Empty;
}
