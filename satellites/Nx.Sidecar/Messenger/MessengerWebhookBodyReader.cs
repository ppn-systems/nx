// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Buffers;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Sidecar.Messenger;

/// <summary>A per-request lease over a pooled webhook body buffer; the buffer is cleared when returned to the pool.</summary>
internal sealed class MessengerWebhookBody : IDisposable
{
    private byte[]? _array;
    private readonly int _length;

    public MessengerWebhookBody(byte[] array, int length)
    {
        _array = array;
        _length = length;
        this.Capacity = array.Length;
    }

    /// <summary>Gets the length of the rented array.</summary>
    public int Capacity { get; }

    /// <summary>Gets the received body bytes.</summary>
    public ReadOnlyMemory<byte> Memory => _array is null ? ReadOnlyMemory<byte>.Empty : new ReadOnlyMemory<byte>(_array, 0, _length);

    public void Dispose()
    {
        byte[]? array = Interlocked.Exchange(ref _array, null);
        if (array is not null)
        {
            ArrayPool<byte>.Shared.Return(array, clearArray: true);
        }
    }
}

/// <summary>Reads a size-capped webhook body into a right-sized pooled buffer.</summary>
internal static class MessengerWebhookBodyReader
{
    public static async Task<MessengerWebhookBody?> ReadAsync(Stream body, long? declaredLength, int maxBytes, CancellationToken ct)
    {
        int initial = (int)Math.Clamp(declaredLength ?? 8192L, 512L, maxBytes);
        byte[] buffer = ArrayPool<byte>.Shared.Rent(initial);
        bool handedOver = false;
        try
        {
            int total = 0;
            while (true)
            {
                int limit = Math.Min(buffer.Length, maxBytes);
                if (total == limit)
                {
                    if (total == maxBytes)
                    {
                        byte[] probe = new byte[1];
                        int extra = await body.ReadAsync(probe.AsMemory(), ct).ConfigureAwait(false);
                        if (extra > 0)
                        {
                            return null;
                        }

                        break;
                    }

                    byte[] bigger = ArrayPool<byte>.Shared.Rent(Math.Min(buffer.Length * 2, maxBytes));
                    Buffer.BlockCopy(buffer, 0, bigger, 0, total);
                    ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
                    buffer = bigger;
                    continue;
                }

                int read = await body.ReadAsync(buffer.AsMemory(total, limit - total), ct).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                total += read;
            }

            MessengerWebhookBody lease = new(buffer, total);
            handedOver = true;
            return lease;
        }
        finally
        {
            if (!handedOver)
            {
                ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
            }
        }
    }
}
