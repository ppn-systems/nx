// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text.Json;
using Nx.Contracts.Common.Discovery;

namespace Nx.Contracts.Common.Activation;

/// <summary>
/// Signs and verifies server activation proofs using ECDSA P-256 (SHA-256) in a Native AOT-safe manner.
/// </summary>
public static class ServerActivationProofVerifier
{
    private const int SupportedVersion = 1;
    private const int P256KeySizeBits = 256;

    /// <summary>
    /// Serializes and signs <paramref name="payload"/> using <paramref name="signingKey"/>, returning
    /// a Base64-encoded <see cref="SignedServerActivationProof"/> envelope suitable for <c>activationToken</c>.
    /// </summary>
    /// <param name="payload">Canonical activation proof payload.</param>
    /// <param name="signingKey">ECDSA P-256 private signing key.</param>
    /// <returns>Base64-encoded signed activation proof token.</returns>
    public static string CreateSignedProofBase64(ServerActivationProofPayload payload, ECDsa signingKey)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentNullException.ThrowIfNull(signingKey);

        if (signingKey.KeySize != P256KeySizeBits)
        {
            throw new ArgumentException("Activation signing key must be ECDSA P-256.", nameof(signingKey));
        }

        byte[] payloadBytes = JsonSerializer.SerializeToUtf8Bytes(
            payload,
            ActivationProofJsonContext.Default.ServerActivationProofPayload);

        byte[] signatureBytes = signingKey.SignData(
            payloadBytes,
            HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

        SignedServerActivationProof envelope = new()
        {
            PayloadBase64 = Convert.ToBase64String(payloadBytes),
            SignatureBase64 = Convert.ToBase64String(signatureBytes),
            KeyId = payload.KeyId,
        };

        byte[] envelopeBytes = JsonSerializer.SerializeToUtf8Bytes(
            envelope,
            ActivationProofJsonContext.Default.SignedServerActivationProof);

        return Convert.ToBase64String(envelopeBytes);
    }

    /// <summary>
    /// Verifies an activation proof token against <paramref name="document"/>, trusted SPKI public keys,
    /// and the current UTC timestamp <paramref name="nowUtc"/>.
    /// </summary>
    /// <param name="activationProofBase64">Base64-encoded <see cref="SignedServerActivationProof"/> token.</param>
    /// <param name="document">Discovery document whose identity fields must match the signed payload.</param>
    /// <param name="trustedSpkiPublicKeysByKeyId">Trusted tenant registry SubjectPublicKeyInfo DER public keys indexed by <c>keyId</c>.</param>
    /// <param name="nowUtc">Current UTC timestamp for validity window checks.</param>
    /// <param name="verifiedPayload">Receives the verified payload when validation succeeds.</param>
    /// <returns><see langword="true"/> if signature, key binding, and validity window all pass; otherwise <see langword="false"/>.</returns>
    public static bool TryVerify(
        string? activationProofBase64,
        ServerDiscoveryDocument document,
        IReadOnlyDictionary<string, byte[]> trustedSpkiPublicKeysByKeyId,
        DateTimeOffset nowUtc,
        out ServerActivationProofPayload? verifiedPayload)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(trustedSpkiPublicKeysByKeyId);

        verifiedPayload = null;
        if (string.IsNullOrWhiteSpace(activationProofBase64) || trustedSpkiPublicKeysByKeyId.Count == 0)
        {
            return false;
        }

        SignedServerActivationProof? envelope;
        try
        {
            byte[] envelopeBytes = Convert.FromBase64String(activationProofBase64.Trim());
            envelope = JsonSerializer.Deserialize(
                envelopeBytes,
                ActivationProofJsonContext.Default.SignedServerActivationProof);
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            return false;
        }

        if (envelope is null
            || string.IsNullOrWhiteSpace(envelope.KeyId)
            || string.IsNullOrWhiteSpace(envelope.PayloadBase64)
            || string.IsNullOrWhiteSpace(envelope.SignatureBase64)
            || !trustedSpkiPublicKeysByKeyId.TryGetValue(envelope.KeyId, out byte[]? spkiBytes)
            || spkiBytes is not { Length: > 0 })
        {
            return false;
        }

        byte[] payloadBytes;
        byte[] signatureBytes;
        try
        {
            payloadBytes = Convert.FromBase64String(envelope.PayloadBase64);
            signatureBytes = Convert.FromBase64String(envelope.SignatureBase64);
        }
        catch (FormatException)
        {
            return false;
        }

        bool signatureValid;
        try
        {
            using ECDsa ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(spkiBytes, out _);
            if (ecdsa.KeySize != P256KeySizeBits)
            {
                return false;
            }

            signatureValid = ecdsa.VerifyData(
                payloadBytes,
                signatureBytes,
                HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (CryptographicException)
        {
            return false;
        }

        if (!signatureValid)
        {
            return false;
        }

        ServerActivationProofPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize(
                payloadBytes,
                ActivationProofJsonContext.Default.ServerActivationProofPayload);
        }
        catch (JsonException)
        {
            return false;
        }

        if (payload is null)
        {
            return false;
        }

        long nowUnix = nowUtc.ToUnixTimeSeconds();
        if (payload.Version != SupportedVersion
            || !string.Equals(payload.KeyId, envelope.KeyId, StringComparison.Ordinal)
            || payload.ServerId == Guid.Empty
            || payload.ServerId != document.ServerId
            || !string.Equals(payload.ServerPublicKeyHex, document.ServerPublicKeyHex, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(payload.WebSocketUrl, document.WebSocketUrl, StringComparison.Ordinal)
            || payload.WireProtocolVersion != document.WireProtocolVersion
            || nowUnix < payload.NotBeforeUnixSeconds
            || nowUnix > payload.NotAfterUnixSeconds)
        {
            return false;
        }

        verifiedPayload = payload;
        return true;
    }
}
