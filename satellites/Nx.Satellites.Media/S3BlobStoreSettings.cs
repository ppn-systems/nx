// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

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
    /// <summary>Returns the type name only so credentials never reach logs.</summary>
    public override string ToString() => nameof(S3BlobStoreSettings);
}
