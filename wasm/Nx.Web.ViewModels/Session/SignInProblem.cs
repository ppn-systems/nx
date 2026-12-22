// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Web.ViewModels.Session;

/// <summary>
/// Why <see cref="AdminSession.SignInAsync"/> did not sign the administrator in.
/// </summary>
public enum SignInProblem
{
    /// <summary>No problem; the sign-in succeeded.</summary>
    None = 0,

    /// <summary>The server rejected the credentials; see <see cref="SignInResult.Failure"/>.</summary>
    Rejected = 1,

    /// <summary>The member holds none of the administration permissions; the session was revoked.</summary>
    NoAdminAccess = 2,

    /// <summary>The server could not be reached or did not answer.</summary>
    Unreachable = 3,

    /// <summary>The client and server wire protocol versions differ; the portal is updating itself.</summary>
    UpdateRequired = 4,

    /// <summary>The server answered with a transient status (rate limit, unavailable, fault).</summary>
    ServerBusy = 5,
}
