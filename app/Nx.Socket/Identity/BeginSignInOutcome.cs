// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.Contracts.Common;
using Nx.Contracts.Identity;

namespace Nx.Socket.Identity;

/// <summary>
/// Client-side result of <see cref="Session.NxSocketSession.BeginOidcSignInAsync"/>.
/// </summary>
public readonly record struct BeginSignInOutcome(
    OpStatus Status,
    IdentityAuthFailure Failure,
    string Nonce,
    long ExpiresAtUnixMs)
{
    /// <summary>Gets a value indicating whether a single-use OIDC nonce was issued.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}
