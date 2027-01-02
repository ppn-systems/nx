// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Socket.Storage;
using Nx.Socket.Storage.Abstractions;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Storage.Abstractions;

namespace Nx.Shell.Services.Storage;

/// <summary>
/// Coordinates S3-backed object upload, completion, and download transfers over <see cref="IStorageSocketClient"/> and <see cref="SidecarStorageHttpClient"/>.
/// </summary>
internal sealed class WorkspaceObjectTransferService : IObjectStorageWorkspaceSession, IDisposable
{
    private readonly IStorageSocketClient _socket;
    private readonly SidecarStorageHttpClient _storageClient;
    private readonly ConcurrentDictionary<Guid, Task<byte[]?>> _inflight = new();

    public WorkspaceObjectTransferService(
        IStorageSocketClient socket,
        SidecarStorageHttpClient storageClient)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(storageClient);
        _socket = socket;
        _storageClient = storageClient;
    }

    public async Task<(OpStatus Status, Guid ObjectId)> UploadAndCommitAsync(
        StorageObjectPurpose purpose,
        Guid roomId,
        PickedMediaFile file,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(file);

        ObjectUploadTicketOutcome ticket = await _socket.RequestObjectUploadTicketAsync(
            purpose,
            roomId,
            file.FileName,
            file.ContentType,
            file.Data.LongLength,
            file.ImageWidth,
            file.ImageHeight,
            ct).ConfigureAwait(false);

        if (!ticket.IsOk || string.IsNullOrWhiteSpace(ticket.SidecarBaseUrl) || string.IsNullOrWhiteSpace(ticket.PresignTicket))
        {
            return (ticket.Status, Guid.Empty);
        }

        bool uploaded = await _storageClient.UploadAsync(
            ticket.SidecarBaseUrl,
            ticket.PresignTicket,
            ticket.ObjectId,
            file.ContentType,
            file.Data,
            ct).ConfigureAwait(false);

        if (!uploaded)
        {
            return (OpStatus.Fault, Guid.Empty);
        }

        OpStatus commitStatus = await _socket.CompleteObjectUploadAsync(ticket.ObjectId, ct).ConfigureAwait(false);
        return (commitStatus, commitStatus == OpStatus.Ok ? ticket.ObjectId : Guid.Empty);
    }

    public bool IsObjectCachedLocally(Guid objectId) => _storageClient.Cache.Contains(objectId);

    /// <summary>Takes the copies of files that no stored message names off this device.</summary>
    public void Release(ReleasedFiles files)
    {
        ArgumentNullException.ThrowIfNull(files);
        foreach (Guid objectId in files.Withdrawn)
        {
            _storageClient.Cache.Forget(objectId);
        }

        foreach (Guid objectId in files.Dropped)
        {
            _storageClient.Cache.Drop(objectId);
        }
    }

    public Task<byte[]?> TryReadCachedObjectBytesAsync(Guid objectId, CancellationToken ct = default)
        => objectId == Guid.Empty
            ? Task.FromResult<byte[]?>(null)
            : _storageClient.Cache.TryReadAsync(objectId, ct);

    public Task<byte[]?> DownloadObjectBytesAsync(Guid objectId, CancellationToken ct = default)
    {
        if (objectId == Guid.Empty)
        {
            return Task.FromResult<byte[]?>(null);
        }

        TaskCompletionSource<byte[]?> source = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<byte[]?> existing = _inflight.GetOrAdd(objectId, source.Task);
        if (!ReferenceEquals(existing, source.Task))
        {
            return existing.WaitAsync(ct);
        }

        _ = this.RunDownloadAsync(objectId, source);
        return source.Task.WaitAsync(ct);
    }

    // The shared download runs with its own token so one waiter cancelling never cancels the others.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Exception is forwarded to every waiter through the TaskCompletionSource.")]
    private async Task RunDownloadAsync(Guid objectId, TaskCompletionSource<byte[]?> source)
    {
        byte[]? result = null;
        Exception? failure = null;
        try
        {
            result = await _storageClient.DownloadAsync(
                objectId,
                async token =>
                {
                    ObjectDownloadTicketOutcome ticket = await _socket
                        .RequestObjectDownloadTicketAsync(objectId, token)
                        .ConfigureAwait(false);
                    if (!ticket.IsOk || string.IsNullOrWhiteSpace(ticket.SidecarBaseUrl) || string.IsNullOrWhiteSpace(ticket.PresignTicket))
                    {
                        return null;
                    }

                    return (ticket.SidecarBaseUrl, ticket.PresignTicket);
                },
                CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            failure = ex;
        }

        // Remove only our own entry, then complete, so a failed download can be retried.
        _ = ((ICollection<KeyValuePair<Guid, Task<byte[]?>>>)_inflight)
            .Remove(new KeyValuePair<Guid, Task<byte[]?>>(objectId, source.Task));
        if (failure is not null)
        {
            source.SetException(failure);
        }
        else
        {
            source.SetResult(result);
        }
    }

    /// <summary>Downloads the avatar and the cover concurrently; an empty id yields <see langword="null"/> without a socket call.</summary>
    public async Task<(byte[]? AvatarBytes, byte[]? CoverBytes)> DownloadProfileMediaAsync(
        Guid avatarObjectId,
        Guid coverObjectId,
        CancellationToken ct = default)
    {
        Task<byte[]?> avatarTask = avatarObjectId != Guid.Empty
            ? this.DownloadObjectBytesAsync(avatarObjectId, ct)
            : Task.FromResult<byte[]?>(null);
        Task<byte[]?> coverTask = coverObjectId != Guid.Empty
            ? this.DownloadObjectBytesAsync(coverObjectId, ct)
            : Task.FromResult<byte[]?>(null);
        _ = await Task.WhenAll(avatarTask, coverTask).ConfigureAwait(false);
        return (await avatarTask.ConfigureAwait(false), await coverTask.ConfigureAwait(false));
    }

    public void Dispose() => _storageClient.Dispose();
}
