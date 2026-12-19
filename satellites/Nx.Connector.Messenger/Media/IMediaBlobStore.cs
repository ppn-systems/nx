// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Connector.Messenger.Media;

/// <summary>Private-bucket object access used by the connector; faked in unit tests, S3-backed in production.</summary>
internal interface IMediaBlobStore
{
    /// <summary>Writes an object under <paramref name="key"/>.</summary>
    Task PutAsync(string key, byte[] bytes, string contentType, CancellationToken ct);

    /// <summary>Reads an object, failing when it is larger than <paramref name="maxBytes"/>.</summary>
    Task<byte[]> GetAsync(string key, long maxBytes, CancellationToken ct);
}

/// <summary>Raised when the bucket cannot be reached or the object cannot be read; the message never contains keys or file names.</summary>
internal sealed class MediaStorageException : System.IO.IOException
{
    public MediaStorageException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}
