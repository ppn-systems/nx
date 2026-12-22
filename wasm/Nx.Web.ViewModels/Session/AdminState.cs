// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Web.ViewModels.Session;

/// <summary>
/// Coarse state of <see cref="AdminSession"/> that drives routing and the shared splash.
/// </summary>
public enum AdminState
{
    /// <summary>Reading the vault and restoring the session; shows the splash.</summary>
    Starting = 0,

    /// <summary>The configuration is invalid; no connection is ever opened.</summary>
    ConfigurationError = 1,

    /// <summary>Not signed in; the sign-in form is shown.</summary>
    SignedOut = 2,

    /// <summary>Signed in but the temporary password must be changed first.</summary>
    MustChangePassword = 3,

    /// <summary>Signed in with at least one administration permission.</summary>
    SignedIn = 4,

    /// <summary>Signed in but the current privacy notice version has not been acknowledged yet.</summary>
    PrivacyNoticeRequired = 5,

    /// <summary>The server key is not trusted yet (confirmation, decline, mismatch or unreachable); no vault read, no connection.</summary>
    ServerTrustRequired = 6,

    /// <summary>The user is choosing which server to connect to (only from sign-in or the trust screen).</summary>
    ChoosingServer = 7,
}
