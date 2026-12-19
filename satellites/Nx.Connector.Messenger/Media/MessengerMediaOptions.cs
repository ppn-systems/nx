// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Globalization;
using Nx.Connector.Messenger.Configuration;
using Nx.Satellites.Media;

namespace Nx.Connector.Messenger.Media;

/// <summary>Media re-hosting settings: the private S3 bucket and the download limits. Secrets never appear in <see cref="ToString"/>.</summary>
internal sealed class MessengerMediaOptions
{
    public const string BucketVariable = "NX_S3_BUCKET";

    /// <summary>Default and hard maximum size of one downloaded media object (25 MB).</summary>
    public const long DefaultMaxBytes = 25L * 1024 * 1024;

    /// <summary>Default Meta CDN host suffixes media may be downloaded from (label-boundary match).</summary>
    public static readonly string[] DefaultHostSuffixes = ["fbcdn.net", "fbsbx.com"];

    public required string Bucket { get; init; }

    /// <summary>Custom S3 endpoint (R2, SeaweedFS, MinIO); <see langword="null"/> uses the AWS endpoint of the region.</summary>
    public string? Endpoint { get; init; }

    public string Region { get; init; } = "us-east-1";

    public required string AccessKey { get; init; }

    public required string SecretKey { get; init; }

    public bool ForcePathStyle { get; init; } = true;

    /// <summary>Server-side encryption method sent on upload (<c>NX_S3_SSE</c>, for example <c>AES256</c>); <see langword="null"/> for none.</summary>
    public string? ServerSideEncryption { get; init; }

    public long MaxBytes { get; init; } = DefaultMaxBytes;

    public IReadOnlyList<string> HostSuffixes { get; init; } = DefaultHostSuffixes;

    public TimeSpan DownloadTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Maximum parallel downloads in the whole process (bodies are buffered; the container is memory-limited).</summary>
    public int Concurrency { get; init; } = 2;

    /// <summary>Maps the S3 fields to the shared blob-store settings.</summary>
    internal S3BlobStoreSettings ToS3Settings() => new(this.Bucket, this.AccessKey, this.SecretKey, this.Endpoint, this.Region, this.ForcePathStyle, this.ServerSideEncryption);

    /// <summary>Reads the media options; <see langword="null"/> when <c>NX_S3_BUCKET</c> is not configured.</summary>
    public static MessengerMediaOptions? Load(Func<string, string?> lookup)
    {
        ArgumentNullException.ThrowIfNull(lookup);
        if (lookup(BucketVariable) is not { Length: > 0 } bucket)
        {
            return null;
        }

        string? suffixText = lookup("NX_MESSENGER_MEDIA_HOST_SUFFIXES");
        string[] suffixes = string.IsNullOrWhiteSpace(suffixText)
            ? DefaultHostSuffixes
            : suffixText.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (suffixes.Length == 0)
        {
            throw new MessengerConfigurationException("NX_MESSENGER_MEDIA_HOST_SUFFIXES must list at least one host suffix.");
        }

        return new MessengerMediaOptions
        {
            Bucket = bucket,
            Endpoint = lookup("NX_S3_ENDPOINT") is { Length: > 0 } endpoint ? endpoint : null,
            Region = lookup("NX_S3_REGION") is { Length: > 0 } region ? region : "us-east-1",
            AccessKey = Require(lookup, "NX_S3_ACCESS_KEY"),
            SecretKey = Require(lookup, "NX_S3_SECRET_KEY"),
            ForcePathStyle = !bool.TryParse(lookup("NX_S3_FORCE_PATH_STYLE"), out bool forcePathStyle) || forcePathStyle,
            ServerSideEncryption = lookup("NX_S3_SSE") is { Length: > 0 } sse ? sse : null,
            MaxBytes = ReadRange(lookup, "NX_MESSENGER_MEDIA_MAX_BYTES", DefaultMaxBytes, 1, DefaultMaxBytes),
            HostSuffixes = suffixes,
            DownloadTimeout = TimeSpan.FromSeconds(ReadRange(lookup, "NX_MESSENGER_MEDIA_TIMEOUT_SECONDS", 30, 1, 60)),
            Concurrency = (int)ReadRange(lookup, "NX_MESSENGER_MEDIA_CONCURRENCY", 2, 1, 4),
        };
    }

    public override string ToString() => nameof(MessengerMediaOptions);

    private static string Require(Func<string, string?> lookup, string name)
        => lookup(name) is { Length: > 0 } value
            ? value
            : throw new MessengerConfigurationException($"Required environment variable {name} is not set.");

    private static long ReadRange(Func<string, string?> lookup, string name, long fallback, long minimum, long maximum)
    {
        if (lookup(name) is not { Length: > 0 } text)
        {
            return fallback;
        }

        return long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out long value) && value >= minimum && value <= maximum
            ? value
            : throw new MessengerConfigurationException($"Environment variable {name} must be an integer between {minimum} and {maximum}.");
    }
}
