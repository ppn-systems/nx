// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Nx.Domain.Storage;
using Nx.Sidecar.Configuration;

namespace Nx.Sidecar.Storage;

/// <summary>
/// Presigns S3-compatible URLs (MinIO, Cloudflare R2, AWS S3) locally with <c>AWSSDK.S3</c>.
/// The URL is signed against the public endpoint because clients upload directly.
/// </summary>
public sealed class AwsS3ObjectUrlPresigner : IObjectUrlPresigner, IDisposable
{
    private readonly AmazonS3Client _client;
    private readonly AmazonS3Client _internalClient;
    private readonly string _bucket;
    private readonly Protocol _protocol;
    private readonly Protocol _internalProtocol;

    /// <summary>Creates a presigner from sidecar options.</summary>
    internal AwsS3ObjectUrlPresigner(SidecarOptions options)
        : this(
            options.S3PublicEndpoint ?? options.S3Endpoint!,
            options.S3Bucket!,
            options.S3Region,
            options.S3AccessKey!,
            options.S3SecretKey!,
            options.S3ForcePathStyle,
            options.S3Endpoint)
    {
    }

    /// <summary>Creates a presigner from explicit settings.</summary>
    public AwsS3ObjectUrlPresigner(
        string publicEndpoint, string bucket, string region, string accessKey, string secretKey, bool forcePathStyle,
        string? internalEndpoint = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(publicEndpoint);
        ArgumentException.ThrowIfNullOrWhiteSpace(bucket);

        _bucket = bucket;
        _protocol = publicEndpoint.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? Protocol.HTTP : Protocol.HTTPS;
        _client = CreateClient(publicEndpoint, region, accessKey, secretKey, forcePathStyle);

        // HEAD and DELETE are consumed by the Host inside the deployment network, never by a client.
        string hostEndpoint = string.IsNullOrWhiteSpace(internalEndpoint) ? publicEndpoint : internalEndpoint;
        _internalClient = CreateClient(hostEndpoint, region, accessKey, secretKey, forcePathStyle);
        _internalProtocol = hostEndpoint.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? Protocol.HTTP : Protocol.HTTPS;
    }

    private static AmazonS3Client CreateClient(string endpoint, string region, string accessKey, string secretKey, bool forcePathStyle)
        => new(
            new BasicAWSCredentials(accessKey, secretKey),
            new AmazonS3Config
            {
                ServiceURL = endpoint,
                ForcePathStyle = forcePathStyle,
                AuthenticationRegion = region,
            });

    /// <inheritdoc />
    public string CreatePresignedUrl(StoragePresignTicket ticket, DateTimeOffset nowUtc, TimeSpan lifetime)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        ArgumentException.ThrowIfNullOrWhiteSpace(ticket.Method);
        ArgumentException.ThrowIfNullOrWhiteSpace(ticket.ObjectKey);

        HttpVerb verb = ticket.Method switch
        {
            StoragePresignMethod.Put => HttpVerb.PUT,
            StoragePresignMethod.Get => HttpVerb.GET,
            StoragePresignMethod.Head => HttpVerb.HEAD,
            StoragePresignMethod.Delete => HttpVerb.DELETE,
            _ => throw new ArgumentOutOfRangeException(nameof(ticket), ticket.Method, "Unsupported presign method."),
        };

        bool hostOnly = verb is HttpVerb.HEAD or HttpVerb.DELETE;
        GetPreSignedUrlRequest request = new()
        {
            BucketName = _bucket,
            Key = ticket.ObjectKey.TrimStart('/'),
            Verb = verb,
            Expires = (nowUtc + lifetime).UtcDateTime,
            Protocol = hostOnly ? _internalProtocol : _protocol,
        };

        if (verb == HttpVerb.PUT)
        {
            // All three are part of the signature: a PUT with a different type or length, or without the condition, is
            // rejected by the object store.
            request.ContentType = ticket.ContentType;
            request.Headers.ContentLength = ticket.SizeBytes;
            request.Headers[UploadPrecondition.Header] = UploadPrecondition.Value;
        }
        else if (verb == HttpVerb.GET)
        {
            // Never let the file origin render user-controlled markup: only raster/video types may be shown inline.
            request.ResponseHeaderOverrides.ContentType = ticket.ContentType;
            if (!StorageDomainPolicy.IsInlineSafeContentType(ticket.ContentType))
            {
                string? name = DownloadFileName.For(ticket);
                request.ResponseHeaderOverrides.ContentDisposition = name is null ? "attachment" : $"attachment; filename=\"{name}\"";
            }
        }

        return (hostOnly ? _internalClient : _client).GetPreSignedURL(request);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _client.Dispose();
        _internalClient.Dispose();
    }
}
