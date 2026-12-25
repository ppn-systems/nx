// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;

namespace Nx.Satellites.Media;

/// <summary>AWSSDK.S3 implementation of <see cref="IMediaBlobStore"/> for the private media bucket (R2, SeaweedFS, MinIO, AWS).</summary>
public sealed class S3MediaBlobStore : IMediaBlobStore, IDisposable
{
    private readonly AmazonS3Client _client;
    private readonly string _bucket;
    private readonly ServerSideEncryptionMethod? _sse;

    /// <summary>Creates the client for the bucket described by <paramref name="settings"/>.</summary>
    public S3MediaBlobStore(S3BlobStoreSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _bucket = settings.Bucket;
        _sse = string.IsNullOrEmpty(settings.ServerSideEncryption) ? null : ServerSideEncryptionMethod.FindValue(settings.ServerSideEncryption);

        // By default the SDK adds a checksum to an upload and asks for one on a download, which not every S3-compatible bucket has.
        AmazonS3Config config = new()
        {
            ForcePathStyle = settings.ForcePathStyle,
            AuthenticationRegion = settings.Region,
            RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
            ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,
        };
        if (!string.IsNullOrEmpty(settings.Endpoint))
        {
            config.ServiceURL = settings.Endpoint;
        }
        else
        {
            config.RegionEndpoint = Amazon.RegionEndpoint.GetBySystemName(settings.Region);
        }

        _client = new AmazonS3Client(new BasicAWSCredentials(settings.AccessKey, settings.SecretKey), config);
    }

    /// <inheritdoc/>
    public async Task PutAsync(string key, byte[] bytes, string contentType, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(bytes);

        // One plain body whose SHA-256 is signed: Cloudflare R2 refuses the SDK's chunked, streaming signature.
        using MemoryStream body = new(bytes, writable: false);
        PutObjectRequest request = new()
        {
            BucketName = _bucket,
            Key = key,
            InputStream = body,
            ContentType = contentType,
            AutoCloseStream = false,
            UseChunkEncoding = false,
        };
        if (_sse is { } method)
        {
            request.ServerSideEncryptionMethod = method;
        }

        try
        {
            _ = await _client.PutObjectAsync(request, ct).ConfigureAwait(false);
        }
        catch (AmazonServiceException ex)
        {
            throw new MediaStorageException("Media upload failed.", ex);
        }
        catch (AmazonClientException ex)
        {
            throw new MediaStorageException("Media upload failed.", ex);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TimeoutException)
        {
            // The SDK lets a connection that was refused, dropped or left unanswered through as it is. A caller that gave up
            // still gets its cancellation.
            ct.ThrowIfCancellationRequested();
            throw new MediaStorageException("Media upload failed.", ex);
        }
    }

    /// <inheritdoc/>
    public async Task DeleteAsync(string key, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        try
        {
            _ = await _client.DeleteObjectAsync(new DeleteObjectRequest { BucketName = _bucket, Key = key }, ct).ConfigureAwait(false);
        }
        catch (AmazonServiceException ex)
        {
            throw new MediaStorageException("Media removal failed.", ex);
        }
        catch (AmazonClientException ex)
        {
            throw new MediaStorageException("Media removal failed.", ex);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TimeoutException)
        {
            // The SDK lets a connection that was refused, dropped or left unanswered through as it is. A caller that gave up
            // still gets its cancellation.
            ct.ThrowIfCancellationRequested();
            throw new MediaStorageException("Media removal failed.", ex);
        }
    }

    /// <inheritdoc/>
    public async Task<byte[]> GetAsync(string key, long maxBytes, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        try
        {
            using GetObjectResponse response = await _client
                .GetObjectAsync(new GetObjectRequest { BucketName = _bucket, Key = key }, ct)
                .ConfigureAwait(false);
            if (response.ContentLength > maxBytes)
            {
                throw new MediaStorageException("Media object is too large.");
            }

            using MemoryStream buffer = new();
            byte[] chunk = new byte[16 * 1024];
            while (true)
            {
                int read = await response.ResponseStream.ReadAsync(chunk, ct).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                if (buffer.Length + read > maxBytes)
                {
                    throw new MediaStorageException("Media object is too large.");
                }

                await buffer.WriteAsync(chunk.AsMemory(0, read), ct).ConfigureAwait(false);
            }

            return buffer.ToArray();
        }
        catch (AmazonServiceException ex)
        {
            throw new MediaStorageException("Media download failed.", ex);
        }
        catch (AmazonClientException ex)
        {
            throw new MediaStorageException("Media download failed.", ex);
        }
    }

    /// <summary>Disposes the underlying S3 client.</summary>
    public void Dispose() => _client.Dispose();
}
