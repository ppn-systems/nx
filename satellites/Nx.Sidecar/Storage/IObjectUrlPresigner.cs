// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.Sidecar.Storage;

/// <summary>Creates short-lived presigned object-storage URLs.</summary>
public interface IObjectUrlPresigner
{
    /// <summary>Creates a presigned URL for the ticket method (<c>PUT</c> or <c>GET</c>).</summary>
    string CreatePresignedUrl(string method, string objectKey, DateTimeOffset nowUtc, TimeSpan lifetime);
}
