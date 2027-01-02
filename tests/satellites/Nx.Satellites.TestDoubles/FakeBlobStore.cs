// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Nx.Satellites.Media;

namespace Nx.Satellites.TestDoubles;

/// <summary>In-memory bucket recording every put; can be told to fail.</summary>
public sealed class FakeBlobStore : IMediaBlobStore
{
    public ConcurrentDictionary<string, (byte[] Bytes, string ContentType)> Objects { get; } = new();

    public int Puts { get; private set; }

    public int Deletes { get; private set; }

    /// <summary>Completes when a hanging removal has started.</summary>
    public TaskCompletionSource DeleteStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public bool Fail { get; set; }

    /// <summary>The error of a put while <see cref="Fail"/> is set.</summary>
    public MediaStorageException Failure { get; set; } = new("bucket down");

    public Task PutAsync(string key, byte[] bytes, string contentType, CancellationToken ct)
    {
        if (this.Fail)
        {
            throw this.Failure;
        }

        this.Puts++;
        this.Objects[key] = (bytes, contentType);
        this.AfterPut?.Invoke();
        return Task.CompletedTask;
    }

    /// <summary>When set, a removal fails with this error.</summary>
    public MediaStorageException? DeleteFailure { get; set; }

    /// <summary>When set, a removal never answers and ignores its token.</summary>
    public bool DeleteHangs { get; set; }

    /// <summary>Runs after a successful put.</summary>
    public Action? AfterPut { get; set; }

    public Task DeleteAsync(string key, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        this.Deletes++;
        if (this.DeleteHangs)
        {
            _ = this.DeleteStarted.TrySetResult();
            return new TaskCompletionSource().Task;
        }

        if (this.DeleteFailure is { } failure)
        {
            throw failure;
        }

        _ = this.Objects.TryRemove(key, out _);
        return Task.CompletedTask;
    }

    /// <summary>The size limit of the last read.</summary>
    public long? ReadLimit { get; private set; }

    public Task<byte[]> GetAsync(string key, long maxBytes, CancellationToken ct)
    {
        this.ReadLimit = maxBytes;
        return this.Objects.TryGetValue(key, out (byte[] Bytes, string ContentType) value)
            ? Task.FromResult(value.Bytes)
            : throw new MediaStorageException("missing");
    }
}
