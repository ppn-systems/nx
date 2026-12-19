// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Security.Cryptography;
using System.Text;

namespace Nx.Sidecar.Messenger;

/// <summary>
/// Verifies Meta webhook authenticity: the <c>X-Hub-Signature-256</c> HMAC over the exact received bytes and the
/// subscription verify token. Every secret comparison is fixed-time over equal-length buffers.
/// </summary>
internal static class MessengerSignatureVerifier
{
    private const string Prefix = "sha256=";

    public static bool IsValidSignature(ReadOnlySpan<byte> rawBody, string? headerValue, string appSecret, string? previousAppSecret)
    {
        if (headerValue is null || !headerValue.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return false;
        }

        if (headerValue.Length != Prefix.Length + 64)
        {
            return false;
        }

        byte[] supplied;
        try
        {
            supplied = Convert.FromHexString(headerValue.AsSpan(Prefix.Length));
        }
        catch (FormatException)
        {
            return false;
        }

        if (Matches(rawBody, appSecret, supplied))
        {
            return true;
        }

        return !string.IsNullOrEmpty(previousAppSecret) && Matches(rawBody, previousAppSecret, supplied);
    }

    public static bool IsValidVerifyToken(string? supplied, string expected)
    {
        if (supplied is null)
        {
            return false;
        }

        byte[] a = SHA256.HashData(Encoding.UTF8.GetBytes(supplied));
        byte[] b = SHA256.HashData(Encoding.UTF8.GetBytes(expected));
        return CryptographicOperations.FixedTimeEquals(a, b);
    }

    private static bool Matches(ReadOnlySpan<byte> rawBody, string secret, ReadOnlySpan<byte> supplied)
    {
        byte[] mac = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), rawBody);
        return CryptographicOperations.FixedTimeEquals(mac, supplied);
    }
}
