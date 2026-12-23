// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Sessions;

namespace Nx.Socket.Sessions;

/// <summary>Transport-neutral result of a sign-in or authenticate request.</summary>
/// <param name="Status">Operation status.</param>
/// <param name="Failure">Failure detail when not OK.</param>
/// <param name="SessionToken">Issued (sign-in) or rotated (resume) token; empty on the overlap branch.</param>
/// <param name="OrganizationId">Organization id.</param>
/// <param name="MemberId">Member id.</param>
/// <param name="DeviceSessionId">Device session id.</param>
/// <param name="DisplayName">Display name.</param>
/// <param name="RoleSlugs">Role slugs.</param>
/// <param name="EffectivePermissions">Effective permission nodes.</param>
/// <param name="MustChangePassword">Whether the member must change the password.</param>
/// <param name="IsOrganizationAdmin">Server-computed organization Admin/Owner flag.</param>
public readonly record struct SessionAuthReply(
    OpStatus Status,
    IdentityAuthFailure Failure,
    string SessionToken,
    Guid OrganizationId,
    Guid MemberId,
    Guid DeviceSessionId,
    string DisplayName,
    string[] RoleSlugs,
    string[] EffectivePermissions,
    bool MustChangePassword,
    bool IsOrganizationAdmin = false)
{
    /// <summary>Gets the organization's name; empty when not known.</summary>
    public string OrganizationName { get; init; } = string.Empty;

    /// <summary>Gets the storage object of the organization's logo; empty when it has none.</summary>
    public Guid OrganizationLogoObjectId { get; init; }

    /// <summary>Never contains the token.</summary>
    public override string ToString()
        => string.Create(CultureInfo.InvariantCulture, $"{nameof(SessionAuthReply)} {{ MemberId = {this.MemberId} }}");
}
