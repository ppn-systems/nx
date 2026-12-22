// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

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
        Span<byte> tag = stackalloc byte[32];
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

        Span<byte> providedTag = stackalloc byte[32];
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

        // The MAC has passed; split the authenticated payload without allocating a string per field.
        Span<Range> fields = stackalloc Range[7];
        if (!TrySplitFields(payloadSpan, fields))
        {
            return false;
        }

        string? method = MatchMethod(payloadSpan[fields[0]]);
        if (method is null)
        {
            return false;
        }

        if (!TryParseGuid(payloadSpan[fields[1]], out Guid organizationId)
            || !TryParseGuid(payloadSpan[fields[2]], out Guid objectId)
            || !TryParseInt64(payloadSpan[fields[5]], out long sizeBytes)
            || !TryParseInt64(payloadSpan[fields[6]], out long expiresAtUnixMs))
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
            ObjectKey = Encoding.UTF8.GetString(payloadSpan[fields[3]]),
            ContentType = Encoding.UTF8.GetString(payloadSpan[fields[4]]),
            SizeBytes = sizeBytes,
            ExpiresAtUnixMs = expiresAtUnixMs,
        };
        return true;
    }

    /// <summary>Splits on <c>|</c> into exactly <c>fields.Length</c> ranges; any other field count fails.</summary>
    private static bool TrySplitFields(ReadOnlySpan<byte> payload, Span<Range> fields)
    {
        int start = 0;
        for (int i = 0; i < fields.Length - 1; i++)
        {
            int idx = payload[start..].IndexOf((byte)'|');
            if (idx < 0)
            {
                return false;
            }

            fields[i] = new Range(start, start + idx);
            start += idx + 1;
        }

        if (payload[start..].IndexOf((byte)'|') >= 0)
        {
            return false;
        }

        fields[^1] = new Range(start, payload.Length);
        return true;
    }

    private static string? MatchMethod(ReadOnlySpan<byte> field)
    {
        // Ordinal, case-sensitive match against the shared vocabulary; no string is created for the method.
        if (Ascii.Equals(field, StoragePresignMethod.Put))
        {
            return StoragePresignMethod.Put;
        }

        if (Ascii.Equals(field, StoragePresignMethod.Get))
        {
            return StoragePresignMethod.Get;
        }

        if (Ascii.Equals(field, StoragePresignMethod.Head))
        {
            return StoragePresignMethod.Head;
        }

        return Ascii.Equals(field, StoragePresignMethod.Delete) ? StoragePresignMethod.Delete : null;
    }

    private static bool TryParseGuid(ReadOnlySpan<byte> field, out Guid value)
    {
        value = default;
        if (field.Length is 0 or > 64)
        {
            return false;
        }

        Span<char> chars = stackalloc char[64];
        int written = Encoding.UTF8.GetChars(field, chars);
        return Guid.TryParse(chars[..written], out value);
    }

    private static bool TryParseInt64(ReadOnlySpan<byte> field, out long value)
        => long.TryParse(field, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

    private static bool TryDecodeParts(string payloadPart, string tagPart, Span<byte> tag, out byte[] payload, out int payloadLength)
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
