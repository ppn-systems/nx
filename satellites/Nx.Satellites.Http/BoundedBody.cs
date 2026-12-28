// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Satellites.Http;

/// <summary>Reads a body into memory under a hard cap.</summary>
public static class BoundedBody
{
    /// <summary>
    /// Returns the whole body, or <see langword="null"/> when it is longer than <paramref name="maxBytes"/> or longer than it
    /// declared. A declared length is read into one buffer of that size; only a body of unknown length grows and is copied.
    /// </summary>
    /// <param name="body">The body to read.</param>
    /// <param name="declaredLength">The length its sender declared, or <see langword="null"/> when it declared none.</param>
    /// <param name="maxBytes">The cap.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <exception cref="EndOfStreamException">The body ended before its declared length.</exception>
    public static async Task<byte[]?> ReadAsync(Stream body, long? declaredLength, long maxBytes, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (declaredLength > maxBytes)
        {
            return null;
        }

        if (declaredLength is { } length)
        {
            byte[] exact = new byte[length];
            await body.ReadExactlyAsync(exact, ct).ConfigureAwait(false);
            return await body.ReadAsync(new byte[1], ct).ConfigureAwait(false) == 0 ? exact : null;
        }

        using MemoryStream buffer = new();
        byte[] chunk = new byte[16 * 1024];
        while (true)
        {
            int read = await body.ReadAsync(chunk, ct).ConfigureAwait(false);
            if (read == 0)
            {
                return buffer.ToArray();
            }

            if (buffer.Length + read > maxBytes)
            {
                return null;
            }

            await buffer.WriteAsync(chunk.AsMemory(0, read), ct).ConfigureAwait(false);
        }
    }
}
