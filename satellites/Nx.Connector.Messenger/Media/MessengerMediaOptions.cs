// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Satellites.Media;
using Nx.Satellites.Runtime;

namespace Nx.Connector.Messenger.Media;

/// <summary>Media re-hosting settings: the private S3 bucket and the download limits. Secrets never appear in <see cref="ToString"/>.</summary>
internal sealed class MessengerMediaOptions
{
    public const string BucketVariable = "NX_S3_BUCKET";

    /// <summary>Default and hard maximum size of one downloaded media object (25 MB).</summary>
    public const long DefaultMaxBytes = 25L * 1024 * 1024;

    /// <summary>Default Meta CDN host suffixes media may be downloaded from (label-boundary match).</summary>
    public static readonly string[] DefaultHostSuffixes = ["fbcdn.net", "fbsbx.com"];

    /// <summary>The private S3 bucket settings (secrets never printed).</summary>
    public required S3BlobStoreSettings S3 { get; init; }

    public long MaxBytes { get; init; } = DefaultMaxBytes;

    public IReadOnlyList<string> HostSuffixes { get; init; } = DefaultHostSuffixes;

    public TimeSpan DownloadTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Files the whole process holds in memory at once, inbound downloads and outbound uploads together (bodies are buffered;
    /// the container is memory-limited).
    /// </summary>
    public int Concurrency { get; init; } = 2;

    /// <summary>Reads the media options; <see langword="null"/> when <c>NX_S3_BUCKET</c> is not configured.</summary>
    public static MessengerMediaOptions? Load(Func<string, string?> lookup)
    {
        ArgumentNullException.ThrowIfNull(lookup);
        if (lookup(BucketVariable) is not { Length: > 0 })
        {
            return null;
        }

        EnvironmentReader reader = new(lookup, static message => new ConnectorConfigurationException(message));
        string[] suffixes = reader.ReadHostSuffixes("NX_MESSENGER_MEDIA_HOST_SUFFIXES", DefaultHostSuffixes);
        return new MessengerMediaOptions
        {
            S3 = S3BlobStoreSettings.Load(lookup, static message => new ConnectorConfigurationException(message))!,
            MaxBytes = reader.ReadRange("NX_MESSENGER_MEDIA_MAX_BYTES", DefaultMaxBytes, 1, DefaultMaxBytes),
            HostSuffixes = suffixes,
            DownloadTimeout = TimeSpan.FromSeconds(reader.ReadRange("NX_MESSENGER_MEDIA_TIMEOUT_SECONDS", 30, 1, 60)),
            Concurrency = (int)reader.ReadRange("NX_MESSENGER_MEDIA_CONCURRENCY", 2, 1, 4),
        };
    }

    public override string ToString() => nameof(MessengerMediaOptions);
}
