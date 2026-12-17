// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.UI.Core.Services;

/// <summary>
/// Client-facing classification of sign-in failures.
/// </summary>
public enum SignInFailure
{
    /// <summary>Sign-in succeeded.</summary>
    None = 0,

    /// <summary>Malformed or incomplete sign-in request.</summary>
    InvalidRequest = 1,

    /// <summary>Account is not pre-provisioned in the target organization.</summary>
    NotProvisioned = 2,

    /// <summary>Incorrect email or password.</summary>
    InvalidCredentials = 3,

    /// <summary>Account has been disabled.</summary>
    AccountDisabled = 4,

    /// <summary>Target organization is suspended.</summary>
    OrganizationSuspended = 5,

    /// <summary>Too many failed sign-in attempts.</summary>
    RateLimited = 6,

    /// <summary>Temporary password must be changed.</summary>
    PasswordChangeRequired = 7,

    /// <summary>Unexpected transport or server failure.</summary>
    UnexpectedError = 8,
}
