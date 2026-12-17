// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Domain.Identity;

/// <summary>
/// Fine-grained Nx permissions evaluated server-side by <c>OrganizationScopeMiddleware</c> and application services.
/// </summary>
public enum NxPermissionKind
{
    /// <summary>No special permission required beyond authentication.</summary>
    None = 0,

    /// <summary>Manage and sign out the caller's own device sessions.</summary>
    SessionManageOwn = 1,

    /// <summary>Post messages or reactions inside rooms where the caller is a member.</summary>
    RoomPost = 2,

    /// <summary>Create and manage member invitations inside the caller's organization.</summary>
    MemberInvite = 3,

    /// <summary>Manage member roles, status, and directory attributes inside the caller's organization.</summary>
    MemberManage = 4,

    /// <summary>Revoke any member's device sessions inside the caller's organization.</summary>
    SessionRevokeAny = 5,

    /// <summary>Audited read-only oversee access (requires explicit <see cref="OrganizationCapabilities.Oversee"/>).</summary>
    OverseeRead = 6,

    /// <summary>Handle assigned omnichannel customer conversations.</summary>
    OmnichannelHandle = 7,

    /// <summary>Supervise and reassign omnichannel queues.</summary>
    OmnichannelSupervise = 8,

    /// <summary>Export organization compliance archives.</summary>
    ComplianceExport = 9,
}
