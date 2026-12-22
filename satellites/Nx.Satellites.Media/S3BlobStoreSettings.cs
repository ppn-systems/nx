// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Satellites.Media;

/// <summary>Connection settings of the private S3-compatible media bucket.</summary>
/// <param name="Bucket">Bucket name.</param>
/// <param name="AccessKey">Access key id.</param>
/// <param name="SecretKey">Secret access key.</param>
/// <param name="Endpoint">Custom S3 endpoint (R2, SeaweedFS, MinIO); <see langword="null"/> uses the AWS endpoint of the region.</param>
/// <param name="Region">Signing region.</param>
/// <param name="ForcePathStyle">Whether path-style addressing is used.</param>
/// <param name="ServerSideEncryption">Server-side encryption method sent on upload (for example <c>AES256</c>); <see langword="null"/> for none.</param>
public sealed record S3BlobStoreSettings(
    string Bucket,
    string AccessKey,
    string SecretKey,
    string? Endpoint = null,
    string Region = "us-east-1",
    bool ForcePathStyle = true,
    string? ServerSideEncryption = null)
{
    /// <summary>
    /// Reads the settings from <c>NX_S3_*</c> variables; <see langword="null"/> when <c>NX_S3_BUCKET</c> is not configured.
    /// A missing access or secret key is reported through <paramref name="fail"/> and names the variable only.
    /// </summary>
    /// <param name="lookup">Variable lookup (the process environment in production).</param>
    /// <param name="fail">Builds the exception thrown for a missing variable.</param>
    public static S3BlobStoreSettings? Load(Func<string, string?> lookup, Func<string, Exception> fail)
    {
        ArgumentNullException.ThrowIfNull(lookup);
        ArgumentNullException.ThrowIfNull(fail);
        if (lookup("NX_S3_BUCKET") is not { Length: > 0 } bucket)
        {
            return null;
        }

        return new S3BlobStoreSettings(
            bucket,
            Require(lookup, fail, "NX_S3_ACCESS_KEY"),
            Require(lookup, fail, "NX_S3_SECRET_KEY"),
            lookup("NX_S3_ENDPOINT") is { Length: > 0 } endpoint ? endpoint : null,
            lookup("NX_S3_REGION") is { Length: > 0 } region ? region : "us-east-1",
            !bool.TryParse(lookup("NX_S3_FORCE_PATH_STYLE"), out bool forcePathStyle) || forcePathStyle,
            lookup("NX_S3_SSE") is { Length: > 0 } sse ? sse : null);
    }

    /// <summary>Returns the type name only so credentials never reach logs.</summary>
    public override string ToString() => nameof(S3BlobStoreSettings);

    private static string Require(Func<string, string?> lookup, Func<string, Exception> fail, string name)
        => lookup(name) is { Length: > 0 } value ? value : throw fail($"Required environment variable {name} is not set.");
}
