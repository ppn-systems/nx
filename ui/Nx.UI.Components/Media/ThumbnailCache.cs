// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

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
    public ThumbnailCache(long maxBytes = DefaultMaxBytes) => this._maxBytes = maxBytes;

    /// <summary>Process-wide instance used by <see cref="Controls.ThumbnailImage"/>.</summary>
    public static ThumbnailCache Shared { get; } = new();

    /// <summary>Number of cached entries.</summary>
    public int Count
    {
        get
        {
            lock (this._gate)
            {
                return this._map.Count;
            }
        }
    }

    /// <summary>Looks up an entry and marks it most recently used.</summary>
    /// <param name="key">Cache key.</param>
    /// <param name="bitmap">The cached bitmap when found.</param>
    /// <returns><see langword="true"/> on a hit.</returns>
    public bool TryGet(ThumbnailKey key, out Bitmap? bitmap)
    {
        lock (this._gate)
        {
            if (this._map.TryGetValue(key, out LinkedListNode<Entry>? node))
            {
                this._lru.Remove(node);
                this._lru.AddFirst(node);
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
        if (size > this._maxBytes)
        {
            return;
        }

        lock (this._gate)
        {
            if (this._map.Remove(key, out LinkedListNode<Entry>? existing))
            {
                this._lru.Remove(existing);
                this._bytes -= existing.Value.Size;
            }

            this._map[key] = this._lru.AddFirst(new Entry(key, bitmap, size));
            this._bytes += size;
            while (this._bytes > this._maxBytes && this._lru.Last is { } last)
            {
                this._lru.RemoveLast();
                _ = this._map.Remove(last.Value.Key);
                this._bytes -= last.Value.Size;
            }
        }
    }

    /// <summary>Drops every entry.</summary>
    public void Clear()
    {
        lock (this._gate)
        {
            this._map.Clear();
            this._lru.Clear();
            this._bytes = 0;
        }
    }

    private readonly record struct Entry(ThumbnailKey Key, Bitmap Bitmap, long Size);
}
