// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;

namespace Nx.Connector.Messenger.Media;

/// <summary>AWSSDK.S3 implementation of <see cref="IMediaBlobStore"/> for the private media bucket (R2, SeaweedFS, MinIO, AWS).</summary>
internal sealed class S3MediaBlobStore : IMediaBlobStore, IDisposable
{
    private readonly AmazonS3Client _client;
    private readonly string _bucket;
    private readonly ServerSideEncryptionMethod? _sse;

    public S3MediaBlobStore(MessengerMediaOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _bucket = options.Bucket;
        _sse = string.IsNullOrEmpty(options.ServerSideEncryption) ? null : ServerSideEncryptionMethod.FindValue(options.ServerSideEncryption);

        AmazonS3Config config = new() { ForcePathStyle = options.ForcePathStyle, AuthenticationRegion = options.Region };
        if (!string.IsNullOrEmpty(options.Endpoint))
        {
            config.ServiceURL = options.Endpoint;
        }
        else
        {
            config.RegionEndpoint = Amazon.RegionEndpoint.GetBySystemName(options.Region);
        }

        _client = new AmazonS3Client(new BasicAWSCredentials(options.AccessKey, options.SecretKey), config);
    }

    public async Task PutAsync(string key, byte[] bytes, string contentType, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(bytes);

        using MemoryStream body = new(bytes, writable: false);
        PutObjectRequest request = new()
        {
            BucketName = _bucket,
            Key = key,
            InputStream = body,
            ContentType = contentType,
            AutoCloseStream = false,
            DisablePayloadSigning = false,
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
    }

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

    public void Dispose() => _client.Dispose();
}
