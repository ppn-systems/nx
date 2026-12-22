// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Connector.Zalo.Configuration;
using Nx.Satellites.Media;
using Nx.Satellites.Runtime;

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

    /// <summary>The private S3 bucket settings (secrets never printed).</summary>
    public required S3BlobStoreSettings S3 { get; init; }

    /// <summary>Cap for image, audio, document and avatar bytes (<c>NX_ZALO_MEDIA_MAX_BYTES</c>); videos use <see cref="VideoMaxBytes"/>.</summary>
    public long MaxBytes { get; init; } = DefaultMaxBytes;

    /// <summary>The single limit handed to the downloader: the largest per-kind cap, which the rehoster then narrows per kind.</summary>
    public long DownloadCeilingBytes => Math.Max(this.MaxBytes, VideoMaxBytes);

    public IReadOnlyList<string> HostSuffixes { get; init; } = DefaultHostSuffixes;

    public TimeSpan DownloadTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Reads the media options; <see langword="null"/> when <c>NX_S3_BUCKET</c> is not configured.</summary>
    public static ZaloMediaOptions? Load(Func<string, string?> lookup)
    {
        ArgumentNullException.ThrowIfNull(lookup);
        EnvironmentReader reader = new(lookup, static message => new ZaloConfigurationException(message));
        if (lookup(BucketVariable) is not { Length: > 0 })
        {
            return null;
        }

        string[] suffixes = reader.ReadHostSuffixes("NX_ZALO_MEDIA_HOST_SUFFIXES", DefaultHostSuffixes);
        int maxBytes = reader.ReadInt("NX_ZALO_MEDIA_MAX_BYTES", (int)DefaultMaxBytes, 1);
        if (maxBytes > VideoMaxBytes)
        {
            throw new ZaloConfigurationException("NX_ZALO_MEDIA_MAX_BYTES must be at most 52428800.");
        }

        return new ZaloMediaOptions
        {
            S3 = S3BlobStoreSettings.Load(lookup, static message => new ZaloConfigurationException(message))!,
            MaxBytes = maxBytes,
            HostSuffixes = suffixes,
        };
    }
}
