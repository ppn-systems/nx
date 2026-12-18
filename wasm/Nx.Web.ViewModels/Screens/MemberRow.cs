// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using Nx.Contracts.Identity;

namespace Nx.Web.ViewModels.Screens;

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
    /// <summary>Gets the localization key of the status cell, or null for a basic row.</summary>
    public string? StatusKey => this.Status switch
    {
        MemberStatus.Active => "Members_Status_Active",
        MemberStatus.Invited => "Members_Status_Invited",
        MemberStatus.Disabled => "Members_Status_Disabled",
        _ => null,
    };
}
