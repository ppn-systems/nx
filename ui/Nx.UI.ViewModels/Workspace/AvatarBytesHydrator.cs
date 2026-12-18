// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>
/// Per-workspace avatar loader: reads each avatar object from the local disk cache (0 network) when present and
/// downloads it exactly once when missing, fanning the bytes out to every requester through the UI dispatcher.
/// </summary>
/// <remarks>Public so the test assembly can reach it without <c>InternalsVisibleTo</c>; not part of the app's API surface.</remarks>
[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "SemaphoreSlim without AvailableWaitHandle holds no unmanaged resources.")]
public sealed class AvatarBytesHydrator
{
    private const int MaxConcurrency = 4;

    private readonly IObjectStorageWorkspaceSession _storage;
    private readonly IUIDispatcher _dispatcher;
    private readonly SemaphoreSlim _gate = new(MaxConcurrency, MaxConcurrency);
    private readonly Lock _sync = new();
    private readonly Dictionary<Guid, byte[]> _bytes = [];
    private readonly Dictionary<Guid, List<Action<byte[]>>> _pending = [];

    /// <summary>Initializes a new <see cref="AvatarBytesHydrator"/>.</summary>
    public AvatarBytesHydrator(IObjectStorageWorkspaceSession storage, IUIDispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(dispatcher);
        _storage = storage;
        _dispatcher = dispatcher;
    }

    /// <summary>Returns memoized bytes for <paramref name="objectId"/> without any I/O.</summary>
    public bool TryGet(Guid objectId, out byte[]? bytes)
    {
        lock (_sync)
        {
            if (_bytes.TryGetValue(objectId, out byte[]? found))
            {
                bytes = found;
                return true;
            }
        }

        bytes = null;
        return false;
    }

    /// <summary>
    /// Requests avatar bytes. Memoized bytes invoke <paramref name="onReady"/> synchronously; otherwise the callback
    /// runs on the UI dispatcher once the (single, shared) background load completes.
    /// </summary>
    public void Request(Guid objectId, Action<byte[]> onReady)
    {
        ArgumentNullException.ThrowIfNull(onReady);
        if (objectId == Guid.Empty)
        {
            return;
        }

        byte[]? memo;
        bool start = false;
        lock (_sync)
        {
            if (_bytes.TryGetValue(objectId, out memo))
            {
                // Invoke outside the lock below.
            }
            else if (_pending.TryGetValue(objectId, out List<Action<byte[]>>? waiters))
            {
                waiters.Add(onReady);
            }
            else
            {
                _pending[objectId] = [onReady];
                start = true;
            }
        }

        if (memo is not null)
        {
            onReady(memo);
            return;
        }

        if (start)
        {
            _ = Task.Run(() => this.LoadAsync(objectId));
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Fire-and-forget best-effort hydration must never leak unobserved exceptions.")]
    private async Task LoadAsync(Guid objectId)
    {
        byte[]? bytes = null;
        try
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (_storage.IsObjectCachedLocally(objectId))
                {
                    bytes = await _storage.TryReadCachedObjectBytesAsync(objectId).ConfigureAwait(false);
                }

                if (bytes is not { Length: > 0 })
                {
                    bytes = await _storage.DownloadObjectBytesAsync(objectId).ConfigureAwait(false);
                }
            }
            finally
            {
                _ = _gate.Release();
            }
        }
        catch (Exception)
        {
            // Best-effort: a later Request may retry; never log payloads.
            bytes = null;
        }

        List<Action<byte[]>> callbacks;
        lock (_sync)
        {
            _ = _pending.Remove(objectId, out List<Action<byte[]>>? waiters);
            callbacks = waiters ?? [];
            if (bytes is { Length: > 0 })
            {
                _bytes[objectId] = bytes;
            }
        }

        if (bytes is not { Length: > 0 })
        {
            return;
        }

        byte[] ready = bytes;
        for (int i = 0; i < callbacks.Count; i++)
        {
            Action<byte[]> cb = callbacks[i];
            _dispatcher.Post(() => cb(ready));
        }
    }
}
