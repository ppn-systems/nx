// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.UI.Components.Services;

/// <summary>Reads a file with a hard size limit that does not depend on the size the platform reports.</summary>
public static class BoundedStreamReader
{
    private const int ChunkBytes = 81920;

    /// <summary>
    /// Reads <paramref name="source"/> to its end, or returns <see langword="null"/> as soon as it yields more than <paramref name="limit"/> bytes.
    /// <paramref name="expectedSize"/> is only a hint: when it is right the bytes are read straight into the result.
    /// </summary>
    public static async Task<byte[]?> ReadAsync(Stream source, ulong? expectedSize, long limit, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(source);
        List<ReadOnlyMemory<byte>> parts = [];
        long total = 0;
        int next = expectedSize is { } expected && expected > 0 && expected <= (ulong)limit ? (int)expected : ChunkBytes;
        while (true)
        {
            byte[] part = new byte[next];
            int read = await source.ReadAtLeastAsync(part, part.Length, throwOnEndOfStream: false, ct).ConfigureAwait(false);
            total += read;
            if (total > limit)
            {
                return null;
            }

            if (read > 0)
            {
                parts.Add(part.AsMemory(0, read));
            }

            if (read < part.Length)
            {
                break;
            }

            // A part that was filled exactly may be the whole file: look for one more byte before allocating another chunk.
            byte[] probe = new byte[1];
            if (await source.ReadAsync(probe, ct).ConfigureAwait(false) == 0)
            {
                break;
            }

            total++;
            if (total > limit)
            {
                return null;
            }

            parts.Add(probe);
            next = ChunkBytes;
        }

        if (parts is [{ } single] && System.Runtime.InteropServices.MemoryMarshal.TryGetArray(single, out ArraySegment<byte> whole)
            && whole.Array is { } array && array.Length == single.Length)
        {
            return array;
        }

        byte[] result = new byte[total];
        int offset = 0;
        foreach (ReadOnlyMemory<byte> part in parts)
        {
            part.CopyTo(result.AsMemory(offset));
            offset += part.Length;
        }

        return result;
    }
}
