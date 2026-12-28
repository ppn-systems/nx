// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Satellites.Media;

/// <summary>Private-bucket object access used by the connector; faked in unit tests, S3-backed in production.</summary>
public interface IMediaBlobStore
{
    /// <summary>Writes an object under <paramref name="key"/>.</summary>
    Task PutAsync(string key, byte[] bytes, string contentType, CancellationToken ct);

    /// <summary>Removes the object under <paramref name="key"/>; removing an absent one succeeds.</summary>
    Task DeleteAsync(string key, CancellationToken ct);

    /// <summary>
    /// Reads an object, failing when it is larger than <paramref name="maxBytes"/>. Every failure of the bucket is a
    /// <see cref="MediaStorageException"/>.
    /// </summary>
    Task<byte[]> GetAsync(string key, long maxBytes, CancellationToken ct);
}

/// <summary>Raised when the bucket cannot be reached or the object cannot be read; the message never contains keys or file names.</summary>
public sealed class MediaStorageException : System.IO.IOException
{
    /// <summary>Creates the exception with a key-free <paramref name="message"/> and an optional <paramref name="inner"/> cause.</summary>
    public MediaStorageException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}
