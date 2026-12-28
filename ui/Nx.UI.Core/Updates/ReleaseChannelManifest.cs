// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Nx.UI.Core.Updates;

/// <summary>Static release channel manifest published as <c>&lt;brand&gt;-latest.json</c> on GitHub Releases.</summary>
public sealed class ReleaseChannelManifest
{
    /// <summary>Manifest schema version (currently <c>1</c>).</summary>
    public int SchemaVersion { get; set; }

    /// <summary>Normalized brand slug (for example <c>nx</c> or <c>sto</c>).</summary>
    public string Brand { get; set; } = string.Empty;

    /// <summary>Release channel name (for example <c>stable</c>).</summary>
    public string Channel { get; set; } = string.Empty;

    /// <summary>Latest semantic version string.</summary>
    public string Version { get; set; } = string.Empty;

    /// <summary>ISO-8601 UTC timestamp when the manifest was generated.</summary>
    public string PublishedAtUtc { get; set; } = string.Empty;

    /// <summary>HTTPS URL to the human-readable release notes page.</summary>
    public string ReleaseNotesUrl { get; set; } = string.Empty;

    /// <summary>Optional minimum supported client version; older clients treat updates as mandatory.</summary>
    public string MinimumSupportedVersion { get; set; } = string.Empty;

    /// <summary>Optional base64-encoded ECDSA P-256 SHA-256 signature over the canonical manifest payload.</summary>
    public string Signature { get; set; } = string.Empty;

    /// <summary>Platform artifact descriptors keyed by target (for example <c>win-x64</c>, <c>win-arm64</c>, <c>android-apk</c>).</summary>
    public Dictionary<string, ReleaseArtifactEntry> Artifacts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Downloadable artifact metadata inside a <see cref="ReleaseChannelManifest"/>.</summary>
public sealed class ReleaseArtifactEntry
{
    /// <summary>Direct HTTPS download URL.</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>Lowercase hex-encoded SHA-256 digest of the artifact.</summary>
    public string Sha256 { get; set; } = string.Empty;

    /// <summary>Exact file size in bytes.</summary>
    public long SizeBytes { get; set; }

    /// <summary>Expected file name on disk.</summary>
    public string FileName { get; set; } = string.Empty;
}

/// <summary>Source-generated JSON serialization context for <see cref="ReleaseChannelManifest"/> under Native AOT.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(ReleaseChannelManifest))]
public partial class ReleaseChannelManifestJsonContext : JsonSerializerContext
{
}
