// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Abstractions.Oidc;

/// <summary>
/// Result returned by <see cref="IOidcTokenVerifier"/>.
/// </summary>
public sealed record OidcVerificationOutcome
{
    /// <summary>Verification status.</summary>
    public required OidcVerificationStatus Status { get; init; }

    /// <summary>Verified claims when <see cref="Status"/> is <see cref="OidcVerificationStatus.Verified"/>.</summary>
    public VerifiedOidcClaims? Claims { get; init; }

    /// <summary>Safe diagnostic reason code (never containing raw tokens or PII).</summary>
    public string DiagnosticReason { get; init; } = string.Empty;

    /// <summary>Creates a successful verification outcome.</summary>
    public static OidcVerificationOutcome Success(VerifiedOidcClaims claims)
        => new() { Status = OidcVerificationStatus.Verified, Claims = claims };

    /// <summary>Creates a failed verification outcome.</summary>
    public static OidcVerificationOutcome Fail(OidcVerificationStatus status, string diagnosticReason)
        => new() { Status = status, DiagnosticReason = diagnosticReason };
}
