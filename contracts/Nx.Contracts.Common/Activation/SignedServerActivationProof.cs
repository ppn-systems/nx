// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Contracts.Common.Activation;

/// <summary>
/// Envelope pairing a Base64-encoded canonical <see cref="ServerActivationProofPayload"/> JSON payload
/// with its ECDSA P-256 SHA-256 signature.
/// </summary>
public sealed record SignedServerActivationProof
{
    /// <summary>Base64-encoded UTF-8 JSON bytes of <see cref="ServerActivationProofPayload"/>.</summary>
    public string PayloadBase64 { get; init; } = string.Empty;

    /// <summary>Base64-encoded IEEE P1363 ECDSA P-256 SHA-256 signature over the decoded payload bytes.</summary>
    public string SignatureBase64 { get; init; } = string.Empty;

    /// <summary>Identifier of the tenant registry root public key that verifies <see cref="SignatureBase64"/>.</summary>
    public string KeyId { get; init; } = string.Empty;
}
