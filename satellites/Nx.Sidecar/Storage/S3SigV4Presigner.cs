// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Nx.Sidecar.Storage;

/// <summary>
/// Pure Native-AOT AWS Signature V4 query-string presigner compatible with MinIO, Cloudflare R2, and AWS S3.
/// </summary>
public static class S3SigV4Presigner
{
    private const string UnsignedPayload = "UNSIGNED-PAYLOAD";

    /// <summary>Creates a short-lived presigned S3 <c>PUT</c> or <c>GET</c> URL.</summary>
    public static string CreatePresignedUrl(
        string endpointUrl,
        string bucket,
        string region,
        string accessKey,
        string secretKey,
        bool forcePathStyle,
        string httpMethod,
        string objectKey,
        DateTimeOffset nowUtc,
        TimeSpan expiresIn)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(endpointUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(bucket);
        ArgumentException.ThrowIfNullOrWhiteSpace(region);
        ArgumentException.ThrowIfNullOrWhiteSpace(accessKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(secretKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(httpMethod);
        ArgumentException.ThrowIfNullOrWhiteSpace(objectKey);

        Uri baseUri = new(endpointUrl.TrimEnd('/') + "/");
        string normalizedMethod = httpMethod.Trim().ToUpperInvariant();
        string normalizedKey = objectKey.TrimStart('/');
        int ttlSeconds = Math.Clamp((int)Math.Ceiling(expiresIn.TotalSeconds), 1, 900);

        string hostHeader;
        string canonicalUri;
        string scheme = baseUri.Scheme;

        if (forcePathStyle)
        {
            hostHeader = baseUri.IsDefaultPort ? baseUri.Host : $"{baseUri.Host}:{baseUri.Port}";
            canonicalUri = $"{baseUri.AbsolutePath.TrimEnd('/')}/{EncodePath(bucket)}/{EncodePath(normalizedKey)}";
        }
        else
        {
            string virtualHost = $"{bucket}.{baseUri.Host}";
            hostHeader = baseUri.IsDefaultPort ? virtualHost : $"{virtualHost}:{baseUri.Port}";
            canonicalUri = $"{baseUri.AbsolutePath.TrimEnd('/')}/{EncodePath(normalizedKey)}";
        }

        string dateStamp = nowUtc.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        string amzDate = nowUtc.ToString("yyyyMMddTHHmmssZ", CultureInfo.InvariantCulture);
        string credentialScope = $"{dateStamp}/{region}/s3/aws4_request";
        string credential = $"{accessKey}/{credentialScope}";

        string canonicalQuery = string.Create(
            CultureInfo.InvariantCulture,
            $"X-Amz-Algorithm=AWS4-HMAC-SHA256&X-Amz-Credential={EncodeQueryComponent(credential)}&X-Amz-Date={amzDate}&X-Amz-Expires={ttlSeconds}&X-Amz-SignedHeaders=host");

        string canonicalHeaders = $"host:{hostHeader}\n";
        string canonicalRequest = $"{normalizedMethod}\n{canonicalUri}\n{canonicalQuery}\n{canonicalHeaders}\nhost\n{UnsignedPayload}";
        string canonicalRequestHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalRequest)));

        string stringToSign = $"AWS4-HMAC-SHA256\n{amzDate}\n{credentialScope}\n{canonicalRequestHash}";
        byte[] signingKey = DeriveSigningKey(secretKey, dateStamp, region, "s3");
        string signature = Convert.ToHexStringLower(HmacSha256(signingKey, Encoding.UTF8.GetBytes(stringToSign)));

        return $"{scheme}://{hostHeader}{canonicalUri}?{canonicalQuery}&X-Amz-Signature={signature}";
    }

    private static byte[] DeriveSigningKey(string secretKey, string dateStamp, string region, string service)
    {
        byte[] kSecret = Encoding.UTF8.GetBytes("AWS4" + secretKey);
        byte[] kDate = HmacSha256(kSecret, Encoding.UTF8.GetBytes(dateStamp));
        byte[] kRegion = HmacSha256(kDate, Encoding.UTF8.GetBytes(region));
        byte[] kService = HmacSha256(kRegion, Encoding.UTF8.GetBytes(service));
        return HmacSha256(kService, Encoding.UTF8.GetBytes("aws4_request"));
    }

    private static byte[] HmacSha256(byte[] key, byte[] data)
        => HMACSHA256.HashData(key, data);

    private static string EncodePath(string path)
    {
        string[] segments = path.Split('/');
        for (int i = 0; i < segments.Length; i++)
        {
            segments[i] = EncodeQueryComponent(segments[i]);
        }

        return string.Join('/', segments);
    }

    private static string EncodeQueryComponent(string value)
        => Uri.EscapeDataString(value);
}
