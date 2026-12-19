// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using Nx.Connector.Zalo.Configuration;
using Nx.Satellites.Media;

namespace Nx.Connector.Zalo.Media;

/// <summary>Media re-hosting settings: the private S3 bucket and the download limits.</summary>
internal sealed class ZaloMediaOptions
{
    public const string BucketVariable = "NX_S3_BUCKET";

    /// <summary>Default size cap of one downloaded or sent image, voice note, file or avatar (25 MiB).</summary>
    public const long DefaultMaxBytes = 25L * 1024 * 1024;

    /// <summary>Size cap of one downloaded video (50 MiB, equal to <c>StorageDomainPolicy.MaxChatAttachmentBytes</c>).</summary>
    public const long VideoMaxBytes = 50L * 1024 * 1024;

    /// <summary>Size cap of one outbound PDF (25 MiB; Zalo's own file limit is unknown, so this stays conservative).</summary>
    public const long OutboundDocumentMaxBytes = 25L * 1024 * 1024;

    /// <summary>Default Zalo CDN host suffixes media may be downloaded from.</summary>
    public static readonly string[] DefaultHostSuffixes = ["zadn.vn", "zdn.vn", "zalo.me", "zaloapp.com"];

    public required string Bucket { get; init; }

    /// <summary>Custom S3 endpoint (R2, SeaweedFS, MinIO); <see langword="null"/> uses the AWS endpoint of the region.</summary>
    public string? Endpoint { get; init; }

    public string Region { get; init; } = "us-east-1";

    public required string AccessKey { get; init; }

    public required string SecretKey { get; init; }

    public bool ForcePathStyle { get; init; } = true;

    /// <summary>Server-side encryption method sent on upload (<c>NX_S3_SSE</c>, for example <c>AES256</c>); <see langword="null"/> for none.</summary>
    public string? ServerSideEncryption { get; init; }

    /// <summary>Cap for image, audio, document and avatar bytes (<c>NX_ZALO_MEDIA_MAX_BYTES</c>); videos use <see cref="VideoMaxBytes"/>.</summary>
    public long MaxBytes { get; init; } = DefaultMaxBytes;

    /// <summary>The single limit handed to the downloader: the largest per-kind cap, which the rehoster then narrows per kind.</summary>
    public long DownloadCeilingBytes => Math.Max(this.MaxBytes, VideoMaxBytes);

    public IReadOnlyList<string> HostSuffixes { get; init; } = DefaultHostSuffixes;

    public TimeSpan DownloadTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Maps the S3 fields to the shared blob-store settings.</summary>
    internal S3BlobStoreSettings ToS3Settings() => new(this.Bucket, this.AccessKey, this.SecretKey, this.Endpoint, this.Region, this.ForcePathStyle, this.ServerSideEncryption);

    /// <summary>Reads the media options; <see langword="null"/> when <c>NX_S3_BUCKET</c> is not configured.</summary>
    public static ZaloMediaOptions? Load(Func<string, string?> lookup)
    {
        ArgumentNullException.ThrowIfNull(lookup);
        if (lookup(BucketVariable) is not { Length: > 0 } bucket)
        {
            return null;
        }

        string? suffixText = lookup("NX_ZALO_MEDIA_HOST_SUFFIXES");
        string[] suffixes = string.IsNullOrWhiteSpace(suffixText)
            ? DefaultHostSuffixes
            : suffixText.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (suffixes.Length == 0)
        {
            throw new ZaloConfigurationException("NX_ZALO_MEDIA_HOST_SUFFIXES must list at least one host suffix.");
        }

        int maxBytes = ZaloConnectorOptions.ReadInt(lookup, "NX_ZALO_MEDIA_MAX_BYTES", (int)DefaultMaxBytes, 1);
        if (maxBytes > VideoMaxBytes)
        {
            throw new ZaloConfigurationException("NX_ZALO_MEDIA_MAX_BYTES must be at most 52428800.");
        }

        return new ZaloMediaOptions
        {
            Bucket = bucket,
            Endpoint = lookup("NX_S3_ENDPOINT") is { Length: > 0 } endpoint ? endpoint : null,
            Region = lookup("NX_S3_REGION") is { Length: > 0 } region ? region : "us-east-1",
            AccessKey = ZaloConnectorOptions.Require(lookup, "NX_S3_ACCESS_KEY"),
            SecretKey = ZaloConnectorOptions.Require(lookup, "NX_S3_SECRET_KEY"),
            ForcePathStyle = !bool.TryParse(lookup("NX_S3_FORCE_PATH_STYLE"), out bool forcePathStyle) || forcePathStyle,
            ServerSideEncryption = lookup("NX_S3_SSE") is { Length: > 0 } sse ? sse : null,
            MaxBytes = maxBytes,
            HostSuffixes = suffixes,
        };
    }
}
