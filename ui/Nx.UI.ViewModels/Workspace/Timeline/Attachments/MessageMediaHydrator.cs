// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Storage.Abstractions;

namespace Nx.UI.ViewModels.Workspace.Timeline.Attachments;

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
    private readonly ConcurrentDictionary<Guid, byte> _failedObjects = new();

    // Counts the reconnects: a load that started before one says nothing about the connection there is now.
    private int _connection;

    /// <summary>Initializes a new <see cref="MessageMediaHydrator"/>.</summary>
    public MessageMediaHydrator(IObjectStorageWorkspaceSession storage, IUIDispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(dispatcher);
        _storage = storage;
        _dispatcher = dispatcher;
    }

    /// <summary>Told on the UI dispatcher, with the room and the message, that a picture could not be downloaded.</summary>
    public Action<Guid, Guid>? DownloadFailed { get; set; }

    /// <summary>Lets the downloads that failed be tried once more: the connection came back.</summary>
    public void ForgetFailures()
    {
        _ = Interlocked.Increment(ref _connection);
        _failedObjects.Clear();
    }

    /// <summary>
    /// Starts background loads for image messages lacking bytes. <paramref name="onBytesReady"/> receives
    /// <c>(roomId, messageId, bytes, loadedFromDisk)</c> on the UI dispatcher. A message in <paramref name="skip"/> is
    /// left without them.
    /// </summary>
    public void Hydrate(
        Guid roomId,
        List<ChatMessageItem> messages,
        bool allowNetworkDownload,
        Action<Guid, Guid, byte[], bool> onBytesReady,
        HashSet<Guid>? skip = null)
    {
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(onBytesReady);

        for (int i = 0; i < messages.Count; i++)
        {
            ChatMessageItem msg = messages[i];
            if (msg.IsRecalled || msg.Attachment is not { IsImage: true, ImageBytes: null } att || att.ObjectId == Guid.Empty || skip?.Contains(msg.MessageId) == true)
            {
                continue;
            }

            Guid objectId = att.ObjectId;
            bool cached = _storage.IsObjectCachedLocally(objectId);
            if (!_pending.TryAdd(msg.MessageId, 0))
            {
                continue;
            }

            Guid messageId = msg.MessageId;
            // A failed download is not repeated, but the file can be on the device by now. Asked after the message was
            // taken: a load that ended just before has remembered its failure.
            bool mayDownload = allowNetworkDownload && !_failedObjects.ContainsKey(objectId);
            if (!cached && !mayDownload)
            {
                _ = _pending.TryRemove(messageId, out _);
                if (_failedObjects.ContainsKey(objectId))
                {
                    this.DownloadFailed?.Invoke(roomId, messageId);
                }

                continue;
            }

            int connection = Volatile.Read(ref _connection);
            _ = Task.Run(() => this.LoadAsync(roomId, messageId, objectId, cached, mayDownload, connection, onBytesReady));
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Fire-and-forget best-effort hydration must never leak unobserved exceptions.")]
    private async Task LoadAsync(
        Guid roomId,
        Guid messageId,
        Guid objectId,
        bool fromDisk,
        bool allowNetworkDownload,
        int connection,
        Action<Guid, Guid, byte[], bool> onBytesReady)
    {
        bool handedOver = false;
        try
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                byte[]? bytes = null;
                if (fromDisk)
                {
                    bytes = await _storage.TryReadCachedObjectBytesAsync(objectId).ConfigureAwait(false);
                    if (bytes is not { Length: > 0 } && allowNetworkDownload)
                    {
                        // Cached file vanished or was unreadable: fall back to one download.
                        fromDisk = false;
                        bytes = await _storage.DownloadObjectBytesAsync(objectId).ConfigureAwait(false);
                    }
                }
                else
                {
                    bytes = await _storage.DownloadObjectBytesAsync(objectId).ConfigureAwait(false);
                }

                if (bytes is { Length: > 0 })
                {
                    bool loadedFromDisk = fromDisk;
                    handedOver = true;
                    // Taken until the row has them: a rebuild in between would read the same picture again.
                    _dispatcher.Post(() =>
                    {
                        _ = _pending.TryRemove(messageId, out _);
                        onBytesReady(roomId, messageId, bytes, loadedFromDisk);
                    });
                }
                else if (!fromDisk)
                {
                    // Only a failed download is remembered. A disk-only miss is not: a later download shows the image.
                    this.RememberFailure(objectId, connection);
                    this.TellFailure(roomId, messageId);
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
        catch (Exception)
        {
            // Best-effort and fire-and-forget: remember a failure that could repeat a download on every rebuild; never log payloads.
            if (!fromDisk || allowNetworkDownload)
            {
                this.RememberFailure(objectId, connection);
                this.TellFailure(roomId, messageId);
            }
        }
        finally
        {
            if (!handedOver)
            {
                _ = _pending.TryRemove(messageId, out _);
            }
        }
    }

    private void TellFailure(Guid roomId, Guid messageId) => _dispatcher.Post(() => this.DownloadFailed?.Invoke(roomId, messageId));

    private void RememberFailure(Guid objectId, int connection)
    {
        if (connection == Volatile.Read(ref _connection))
        {
            _ = _failedObjects.TryAdd(objectId, 0);
        }
    }
}
