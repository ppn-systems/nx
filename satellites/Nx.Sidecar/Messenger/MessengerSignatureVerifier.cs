// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Buffers;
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
    private const int StackLimit = 256;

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

        Span<byte> supplied = stackalloc byte[32];
        if (Convert.FromHexString(headerValue.AsSpan(Prefix.Length), supplied, out _, out int written) != OperationStatus.Done || written != 32)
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

        Span<byte> a = stackalloc byte[32];
        Span<byte> b = stackalloc byte[32];
        Hash(supplied, a);
        Hash(expected, b);
        return CryptographicOperations.FixedTimeEquals(a, b);
    }

    private static void Hash(string value, Span<byte> destination)
    {
        if (Encoding.UTF8.GetMaxByteCount(value.Length) <= StackLimit)
        {
            Span<byte> bytes = stackalloc byte[StackLimit];
            int n = Encoding.UTF8.GetBytes(value, bytes);
            _ = SHA256.TryHashData(bytes[..n], destination, out _);
            CryptographicOperations.ZeroMemory(bytes[..n]);
            return;
        }

        byte[] heap = Encoding.UTF8.GetBytes(value);
        _ = SHA256.TryHashData(heap, destination, out _);
        CryptographicOperations.ZeroMemory(heap);
    }

    private static bool Matches(ReadOnlySpan<byte> rawBody, string secret, ReadOnlySpan<byte> supplied)
    {
        Span<byte> mac = stackalloc byte[32];
        if (Encoding.UTF8.GetMaxByteCount(secret.Length) <= StackLimit)
        {
            Span<byte> key = stackalloc byte[StackLimit];
            int n = Encoding.UTF8.GetBytes(secret, key);
            _ = HMACSHA256.TryHashData(key[..n], rawBody, mac, out _);
            CryptographicOperations.ZeroMemory(key[..n]);
        }
        else
        {
            byte[] heap = Encoding.UTF8.GetBytes(secret);
            _ = HMACSHA256.TryHashData(heap, rawBody, mac, out _);
            CryptographicOperations.ZeroMemory(heap);
        }

        return CryptographicOperations.FixedTimeEquals(mac, supplied);
    }
}
