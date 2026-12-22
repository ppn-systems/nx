// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace Nx.FCM.Providers;

/// <summary>Minimal compact-JWS helpers (RS256 for Google, ES256 for APNs). Hand-written to stay AOT-safe.</summary>
internal static class Jwt
{
    public static string SignRs256(string headerJson, string payloadJson, RSA key)
    {
        string signingInput = Encode(headerJson, payloadJson);
        byte[] signature = key.SignData(Encoding.ASCII.GetBytes(signingInput), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return signingInput + "." + Base64Url.EncodeToString(signature);
    }

    public static string SignEs256(string headerJson, string payloadJson, ECDsa key)
    {
        string signingInput = Encode(headerJson, payloadJson);
        byte[] signature = key.SignData(
            Encoding.ASCII.GetBytes(signingInput),
            HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return signingInput + "." + Base64Url.EncodeToString(signature);
    }

    private static string Encode(string headerJson, string payloadJson)
        => Base64Url.EncodeToString(Encoding.UTF8.GetBytes(headerJson))
           + "." + Base64Url.EncodeToString(Encoding.UTF8.GetBytes(payloadJson));
}
