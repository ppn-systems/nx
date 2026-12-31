// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;

namespace Nx.Web.ViewModels.Screens.People;

/// <summary>
/// One row of the members table. Rows from the basic directory carry no status, roles or device information.
/// </summary>
public sealed record MemberRow(
    Guid MemberId,
    string DisplayName,
    string Email,
    MemberStatus? Status,
    IReadOnlyList<string> RoleSlugs,
    long LastSeenAtUnixMs,
    int ActiveSessionCount)
{
    /// <summary>Gets the roles with their expiry, in the order of <see cref="RoleSlugs"/>; empty on a basic row.</summary>
    public IReadOnlyList<RoleGrantWire> RoleGrants { get; init; } = [];

    /// <summary>Gets a value indicating whether the member still has to replace the temporary password.</summary>
    public bool MustChangePassword { get; init; }

    /// <summary>Gets the creation time as Unix milliseconds, or 0 on a basic row.</summary>
    public long CreatedAtUnixMs { get; init; }

    /// <summary>
    /// Gets a value indicating whether this member's personal data was erased: erasure leaves a disabled account with
    /// an empty name and no e-mail, which no normal account has.
    /// </summary>
    public bool IsErased => this.Status == MemberStatus.Disabled
        && string.IsNullOrEmpty(this.DisplayName)
        && string.IsNullOrEmpty(this.Email);

    /// <summary>Gets the localization key of the status cell, or null for a basic row.</summary>
    public string? StatusKey => this.Status switch
    {
        MemberStatus.Active => "Members_Status_Active",
        MemberStatus.Invited => "Members_Status_Invited",
        MemberStatus.Disabled => "Members_Status_Disabled",
        _ => null,
    };
}
