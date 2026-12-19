// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Globalization;
using System.Text;
using Nalix.Codec.Security.Hashing;
using Nalix.Codec.Security.Primitives;
using Nx.Abstractions.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;

namespace Nx.Infrastructure.Storage;

/// <summary>
/// Signs and verifies <see cref="StoragePresignTicket"/> instances using Nalix <see cref="HmacKeccak256"/>
/// cryptographic primitives.
/// </summary>
public sealed class HmacKeccakStorageTicketSigner : IStorageTicketSigner
{
    private readonly byte[] _secretKey;

    /// <summary>Initializes a new <see cref="HmacKeccakStorageTicketSigner"/>.</summary>
    public HmacKeccakStorageTicketSigner(string secret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(secret);
        _secretKey = Keccak256.HashData(Encoding.UTF8.GetBytes(secret));
    }

    /// <inheritdoc />
    public string Sign(StoragePresignTicket ticket)
    {
        ArgumentNullException.ThrowIfNull(ticket);

        string payload = BuildPayloadString(ticket);
        byte[] payloadBytes = Encoding.UTF8.GetBytes(payload);
        byte[] tag = new byte[32];
        HmacKeccak256.Compute(_secretKey, payloadBytes, tag);
        return $"{Base64Url.EncodeToString(payloadBytes)}.{Base64Url.EncodeToString(tag)}";
    }

    /// <inheritdoc />
    public bool TryVerify(string? encodedTicket, DateTimeOffset nowUtc, out StoragePresignTicket? ticket)
    {
        ticket = null;
        if (string.IsNullOrWhiteSpace(encodedTicket))
        {
            return false;
        }

        int dotIndex = encodedTicket.IndexOf('.', StringComparison.Ordinal);
        if (dotIndex <= 0 || dotIndex >= encodedTicket.Length - 1)
        {
            return false;
        }

        string payloadPart = encodedTicket[..dotIndex];
        string tagPart = encodedTicket[(dotIndex + 1)..];
        if (payloadPart.Length > 2048 || tagPart.Length > 64)
        {
            return false;
        }

        byte[] providedTag = new byte[32];
        if (!TryDecodeParts(payloadPart, tagPart, providedTag, out byte[] payloadBuffer, out int payloadLength))
        {
            return false;
        }

        ReadOnlySpan<byte> payloadSpan = payloadBuffer.AsSpan(0, payloadLength);
        Span<byte> expectedTag = stackalloc byte[32];
        HmacKeccak256.Compute(_secretKey, payloadSpan, expectedTag);
        if (!BitwiseOperations.FixedTimeEquals(providedTag, expectedTag))
        {
            return false;
        }

        string payload = Encoding.UTF8.GetString(payloadSpan);
        string[] parts = payload.Split('|');
        if (parts.Length != 7)
        {
            return false;
        }

        string method = parts[0];
        if (method is not ("PUT" or "GET" or "HEAD" or "DELETE"))
        {
            return false;
        }

        if (!Guid.TryParse(parts[1], out Guid organizationId)
            || !Guid.TryParse(parts[2], out Guid objectId)
            || !long.TryParse(parts[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out long sizeBytes)
            || !long.TryParse(parts[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out long expiresAtUnixMs))
        {
            return false;
        }

        if (nowUtc.ToUnixTimeMilliseconds() > expiresAtUnixMs)
        {
            return false;
        }

        ticket = new StoragePresignTicket
        {
            Method = method,
            OrganizationId = new OrganizationId(organizationId),
            ObjectId = new StorageObjectId(objectId),
            ObjectKey = parts[3],
            ContentType = parts[4],
            SizeBytes = sizeBytes,
            ExpiresAtUnixMs = expiresAtUnixMs,
        };
        return true;
    }

    private static bool TryDecodeParts(string payloadPart, string tagPart, byte[] tag, out byte[] payload, out int payloadLength)
    {
        payload = [];
        payloadLength = 0;
        try
        {
            byte[] buffer = new byte[Base64Url.GetMaxDecodedLength(payloadPart.Length)];
            if (!Base64Url.TryDecodeFromChars(payloadPart, buffer, out int written)
                || !Base64Url.TryDecodeFromChars(tagPart, tag, out int tagLength)
                || tagLength != 32)
            {
                return false;
            }

            payload = buffer;
            payloadLength = written;
            return true;
        }
        catch (FormatException)
        {
            // Malformed base64url is an invalid ticket, never a server error.
            return false;
        }
    }

    private static string BuildPayloadString(StoragePresignTicket ticket)
        => string.Create(
            CultureInfo.InvariantCulture,
            $"{ticket.Method}|{ticket.OrganizationId.Value:N}|{ticket.ObjectId.Value:N}|{ticket.ObjectKey}|{ticket.ContentType}|{ticket.SizeBytes}|{ticket.ExpiresAtUnixMs}");

    /// <summary>Derives a deterministic dev fallback secret when <c>NX_STORAGE_TICKET_SECRET</c> is unset in Development.</summary>
    public static string DeriveDevelopmentDefaultSecret()
    {
        Span<byte> buf = stackalloc byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(buf, 0x4E58_5333_4445_5631L);
        return Convert.ToHexStringLower(Keccak256.HashData(buf));
    }
}
