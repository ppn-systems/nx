// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;

namespace Nx.Application.Tests.Fixtures;

/// <summary>
/// Counts PostgreSQL frontend messages of ONE connection from the client-to-server byte stream, independent of how the bytes
/// are sliced across socket reads. One exchange is one request the server must answer: a Sync (<c>S</c>) or a simple Query (<c>Q</c>).
/// </summary>
internal sealed class PgFrameCounter
{
    internal const int TraceCapacity = 256;

    private readonly Action<char>? _onMessage;
    private readonly byte[] _header = new byte[5];
    private readonly char[] _trace = new char[TraceCapacity];
    private readonly Lock _traceGate = new();

    private bool _started;
    private int _headerLength;
    private int _payloadRemaining;
    private int _traceCount;
    private int _exchanges;

    internal PgFrameCounter(Action<char>? onMessage = null) => _onMessage = onMessage;

    internal int Exchanges => Volatile.Read(ref _exchanges);

    /// <summary>Message tags seen so far (startup is <c>^</c>), oldest first, newest <see cref="TraceCapacity"/> kept.</summary>
    internal string Trace
    {
        get
        {
            lock (_traceGate)
            {
                int length = Math.Min(_traceCount, TraceCapacity);
                char[] ordered = new char[length];
                for (int i = 0; i < length; i++)
                {
                    ordered[i] = _trace[(_traceCount - length + i) % TraceCapacity];
                }

                return new string(ordered);
            }
        }
    }

    internal void Feed(ReadOnlySpan<byte> bytes)
    {
        int offset = 0;
        while (offset < bytes.Length)
        {
            if (_payloadRemaining > 0)
            {
                int skip = Math.Min(_payloadRemaining, bytes.Length - offset);
                _payloadRemaining -= skip;
                offset += skip;
                continue;
            }

            int headerSize = _started ? 5 : 4;
            int take = Math.Min(headerSize - _headerLength, bytes.Length - offset);
            bytes.Slice(offset, take).CopyTo(_header.AsSpan(_headerLength));
            _headerLength += take;
            offset += take;
            if (_headerLength < headerSize)
            {
                continue;
            }

            char tag;
            int lengthOffset;
            if (_started)
            {
                tag = (char)_header[0];
                lengthOffset = 1;
            }
            else
            {
                tag = '^';
                lengthOffset = 0;
                _started = true;
            }

            int length = (_header[lengthOffset] << 24) | (_header[lengthOffset + 1] << 16) | (_header[lengthOffset + 2] << 8) | _header[lengthOffset + 3];
            _payloadRemaining = Math.Max(0, length - 4);
            _headerLength = 0;
            this.Record(tag);
        }
    }

    private void Record(char tag)
    {
        lock (_traceGate)
        {
            _trace[_traceCount % TraceCapacity] = tag;
            _traceCount++;
        }

        if (tag is 'S' or 'Q')
        {
            _ = Interlocked.Increment(ref _exchanges);
        }

        _onMessage?.Invoke(tag);
    }
}
