// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Nx.Sidecar.Configuration;

namespace Nx.Sidecar.Storage;

/// <summary>
/// Presigns S3-compatible URLs (MinIO, Cloudflare R2, AWS S3) locally with <c>AWSSDK.S3</c>.
/// The URL is signed against the public endpoint because clients upload directly.
/// </summary>
public sealed class AwsS3ObjectUrlPresigner : IObjectUrlPresigner, IDisposable
{
    private readonly AmazonS3Client _client;
    private readonly string _bucket;
    private readonly Protocol _protocol;

    /// <summary>Creates a presigner from sidecar options.</summary>
    internal AwsS3ObjectUrlPresigner(SidecarOptions options)
        : this(
            options.S3PublicEndpoint ?? options.S3Endpoint!,
            options.S3Bucket!,
            options.S3Region,
            options.S3AccessKey!,
            options.S3SecretKey!,
            options.S3ForcePathStyle)
    {
    }

    /// <summary>Creates a presigner from explicit settings.</summary>
    public AwsS3ObjectUrlPresigner(
        string publicEndpoint, string bucket, string region, string accessKey, string secretKey, bool forcePathStyle)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(publicEndpoint);
        ArgumentException.ThrowIfNullOrWhiteSpace(bucket);

        _bucket = bucket;
        _protocol = publicEndpoint.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? Protocol.HTTP : Protocol.HTTPS;
        _client = new AmazonS3Client(
            new BasicAWSCredentials(accessKey, secretKey),
            new AmazonS3Config
            {
                ServiceURL = publicEndpoint,
                ForcePathStyle = forcePathStyle,
                AuthenticationRegion = region,
            });
    }

    /// <inheritdoc />
    public string CreatePresignedUrl(string method, string objectKey, DateTimeOffset nowUtc, TimeSpan lifetime)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(method);
        ArgumentException.ThrowIfNullOrWhiteSpace(objectKey);

        HttpVerb verb = method.Trim().ToUpperInvariant() switch
        {
            "PUT" => HttpVerb.PUT,
            "GET" => HttpVerb.GET,
            _ => throw new ArgumentOutOfRangeException(nameof(method), method, "Unsupported presign method."),
        };

        return _client.GetPreSignedURL(new GetPreSignedUrlRequest
        {
            BucketName = _bucket,
            Key = objectKey.TrimStart('/'),
            Verb = verb,
            Expires = (nowUtc + lifetime).UtcDateTime,
            Protocol = _protocol,
        });
    }

    /// <inheritdoc />
    public void Dispose() => _client.Dispose();
}
