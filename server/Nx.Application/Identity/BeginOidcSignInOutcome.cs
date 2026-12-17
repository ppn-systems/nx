// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.Application.Identity;

/// <summary>
/// Result of minting a single-use OIDC nonce for a connection.
/// </summary>
public sealed record BeginOidcSignInOutcome(
    bool Succeeded,
    IdentityAuthFailureReason Failure,
    string Nonce,
    DateTimeOffset ExpiresAtUtc);
