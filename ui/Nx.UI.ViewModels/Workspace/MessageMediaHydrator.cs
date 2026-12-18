// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>
/// Fire-and-forget background loader that fills image-message bytes from the local disk cache
/// (0 network) or, when allowed, downloads each missing object once.
/// </summary>
/// <remarks>Public so the test assembly can reach it without <c>InternalsVisibleTo</c>; not part of the app's API surface.</remarks>
[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "SemaphoreSlim without AvailableWaitHandle holds no unmanaged resources.")]
public sealed class MessageMediaHydrator
{
    private const int MaxConcurrency = 4;

    private readonly IObjectStorageWorkspaceSession _storage;
    private readonly IUIDispatcher _dispatcher;
    private readonly SemaphoreSlim _gate = new(MaxConcurrency, MaxConcurrency);
    private readonly ConcurrentDictionary<Guid, byte> _pending = new();

    /// <summary>Initializes a new <see cref="MessageMediaHydrator"/>.</summary>
    public MessageMediaHydrator(IObjectStorageWorkspaceSession storage, IUIDispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(dispatcher);
        _storage = storage;
        _dispatcher = dispatcher;
    }

    /// <summary>
    /// Starts background loads for image messages lacking bytes. <paramref name="onBytesReady"/> receives
    /// <c>(roomId, messageId, bytes, loadedFromDisk)</c> on the UI dispatcher.
    /// </summary>
    public void Hydrate(
        Guid roomId,
        List<ChatMessageItem> messages,
        bool allowNetworkDownload,
        Action<Guid, Guid, byte[], bool> onBytesReady)
    {
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(onBytesReady);

        for (int i = 0; i < messages.Count; i++)
        {
            ChatMessageItem msg = messages[i];
            if (msg.IsRecalled || msg.Attachment is not { IsImage: true, ImageBytes: null } att || att.ObjectId == Guid.Empty)
            {
                continue;
            }

            Guid objectId = att.ObjectId;
            bool cached = _storage.IsObjectCachedLocally(objectId);
            if (!cached && !allowNetworkDownload)
            {
                continue;
            }

            if (!_pending.TryAdd(msg.MessageId, 0))
            {
                continue;
            }

            Guid messageId = msg.MessageId;
            _ = Task.Run(() => this.LoadAsync(roomId, messageId, objectId, cached, onBytesReady));
        }
    }

    private async Task LoadAsync(
        Guid roomId,
        Guid messageId,
        Guid objectId,
        bool fromDisk,
        Action<Guid, Guid, byte[], bool> onBytesReady)
    {
        try
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                byte[]? bytes = fromDisk
                    ? await _storage.TryReadCachedObjectBytesAsync(objectId).ConfigureAwait(false)
                    : await _storage.DownloadObjectBytesAsync(objectId).ConfigureAwait(false);
                if (bytes is { Length: > 0 })
                {
                    _dispatcher.Post(() => onBytesReady(roomId, messageId, bytes, fromDisk));
                }
            }
            finally
            {
                _ = _gate.Release();
            }
        }
        catch (OperationCanceledException)
        {
            // Cancelled; nothing to report.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or InvalidOperationException)
        {
            // Hydration is best-effort; never surface or log payloads.
        }
        finally
        {
            _ = _pending.TryRemove(messageId, out _);
        }
    }
}
