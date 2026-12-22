// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.UI.Storage;

/// <summary>
/// Serialized atomic JSON file reader/writer using <see cref="Lock"/> and Native AOT <see cref="JsonTypeInfo{T}"/>.
/// </summary>
internal sealed class AtomicJsonFileStore<T>
    where T : class
{
    private readonly string _filePath;
    private readonly JsonTypeInfo<T> _typeInfo;
    private readonly Func<T> _defaultFactory;
    private readonly Lock _sync = new();
    private Task _tail = Task.CompletedTask;

    public AtomicJsonFileStore(string filePath, JsonTypeInfo<T> typeInfo, Func<T> defaultFactory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(typeInfo);
        ArgumentNullException.ThrowIfNull(defaultFactory);

        _filePath = filePath;
        _typeInfo = typeInfo;
        _defaultFactory = defaultFactory;
    }

    public Task<T> LoadAsync(CancellationToken ct = default)
        => this.EnqueueAsync(() => this.LoadUnsafeAsync(ct));

    public Task SaveAsync(T value, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(value);
        return this.EnqueueAsync(async () =>
        {
            await this.WriteUnsafeAsync(value, ct).ConfigureAwait(false);
            return true;
        });
    }

    public Task MutateAsync(Action<T> mutate, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(mutate);
        return this.EnqueueAsync(async () =>
        {
            T current = await this.LoadUnsafeAsync(ct).ConfigureAwait(false);
            mutate(current);
            await this.WriteUnsafeAsync(current, ct).ConfigureAwait(false);
            return true;
        });
    }

    private Task<TResult> EnqueueAsync<TResult>(Func<Task<TResult>> operation)
    {
        lock (_sync)
        {
            Task<TResult> work = RunAfterTailAsync(_tail, operation);
            _tail = ObserveCompletionAsync(work);
            return work;
        }
    }

    private static async Task<TResult> RunAfterTailAsync<TResult>(Task previous, Func<Task<TResult>> operation)
    {
        await previous.ConfigureAwait(false);
        return await operation().ConfigureAwait(false);
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Tail observer prevents a cancelled or failed I/O operation from poisoning subsequent queued operations.")]
    private static async Task ObserveCompletionAsync(Task work)
    {
        try
        {
            await work.ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Individual callers observe exceptions on their returned Task; the shared tail remains fault-free.
        }
    }

    private async Task<T> LoadUnsafeAsync(CancellationToken ct)
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return _defaultFactory();
            }

            byte[] jsonBytes = await File.ReadAllBytesAsync(_filePath, ct).ConfigureAwait(false);
            T? loaded = JsonSerializer.Deserialize(jsonBytes, _typeInfo);
            return loaded ?? _defaultFactory();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return _defaultFactory();
        }
    }

    private async Task WriteUnsafeAsync(T value, CancellationToken ct)
    {
        try
        {
            string? directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(directory))
            {
                _ = Directory.CreateDirectory(directory);
            }

            byte[] jsonBytes = JsonSerializer.SerializeToUtf8Bytes(value, _typeInfo);
            string tempPath = _filePath + ".tmp";
            await File.WriteAllBytesAsync(tempPath, jsonBytes, ct).ConfigureAwait(false);
            File.Move(tempPath, _filePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Keep UI responsive even if local app-data folder is read-only.
        }
    }
}
