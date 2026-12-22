// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using Avalonia.Media.Imaging;

namespace Nx.UI.Components.Media;

/// <summary>Cache key: a storage object at a decoded width.</summary>
/// <param name="ObjectId">Storage object id.</param>
/// <param name="Width">Decoded width in pixels.</param>
public readonly record struct ThumbnailKey(Guid ObjectId, int Width);

/// <summary>
/// Bounded LRU of decoded thumbnails, budgeted in decoded bytes. Evicted bitmaps are not disposed
/// (controls own their display lifetime); the reference is dropped and the GC finalises them.
/// </summary>
public sealed class ThumbnailCache
{
    private const long DefaultMaxBytes = 24L * 1024 * 1024;

    private readonly Lock _gate = new();
    private readonly Dictionary<ThumbnailKey, LinkedListNode<Entry>> _map = [];
    private readonly LinkedList<Entry> _lru = new();
    private readonly long _maxBytes;
    private long _bytes;

    /// <summary>Initializes a cache with the given decoded-byte budget.</summary>
    /// <param name="maxBytes">Budget in decoded bytes (width * height * 4).</param>
    public ThumbnailCache(long maxBytes = DefaultMaxBytes) => _maxBytes = maxBytes;

    /// <summary>Process-wide instance used by <see cref="Controls.ThumbnailImage"/>.</summary>
    public static ThumbnailCache Shared { get; } = new();

    /// <summary>Number of cached entries.</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _map.Count;
            }
        }
    }

    /// <summary>Looks up an entry and marks it most recently used.</summary>
    /// <param name="key">Cache key.</param>
    /// <param name="bitmap">The cached bitmap when found.</param>
    /// <returns><see langword="true"/> on a hit.</returns>
    public bool TryGet(ThumbnailKey key, out Bitmap? bitmap)
    {
        lock (_gate)
        {
            if (_map.TryGetValue(key, out LinkedListNode<Entry>? node))
            {
                _lru.Remove(node);
                _lru.AddFirst(node);
                bitmap = node.Value.Bitmap;
                return true;
            }
        }

        bitmap = null;
        return false;
    }

    /// <summary>Adds an entry, evicting least recently used ones until under budget. An entry larger than the whole budget is not cached.</summary>
    /// <param name="key">Cache key.</param>
    /// <param name="bitmap">Decoded bitmap.</param>
    public void Add(ThumbnailKey key, Bitmap bitmap)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        long size = (long)bitmap.PixelSize.Width * bitmap.PixelSize.Height * 4;
        if (size > _maxBytes)
        {
            return;
        }

        lock (_gate)
        {
            if (_map.Remove(key, out LinkedListNode<Entry>? existing))
            {
                _lru.Remove(existing);
                _bytes -= existing.Value.Size;
            }

            _map[key] = _lru.AddFirst(new Entry(key, bitmap, size));
            _bytes += size;
            while (_bytes > _maxBytes && _lru.Last is { } last)
            {
                _lru.RemoveLast();
                _ = _map.Remove(last.Value.Key);
                _bytes -= last.Value.Size;
            }
        }
    }

    /// <summary>Drops every entry.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _map.Clear();
            _lru.Clear();
            _bytes = 0;
        }
    }

    private readonly record struct Entry(ThumbnailKey Key, Bitmap Bitmap, long Size);
}
