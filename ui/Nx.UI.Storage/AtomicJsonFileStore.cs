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
/// A file that cannot be read or parsed gives the default value, unless the store was given what to do with a damaged one:
/// then a read error reaches the caller, and a damaged file is kept aside and replaced by the rebuilt value.
/// </summary>
internal sealed class AtomicJsonFileStore<T>
    where T : class
{
    private readonly string _filePath;
    private readonly JsonTypeInfo<T> _typeInfo;
    private readonly Func<T> _defaultFactory;
    private readonly Func<CancellationToken, Task<T>>? _rebuild;
    private readonly Func<T, bool>? _isValid;
    private readonly Lock _sync = new();
    private Task _tail = Task.CompletedTask;

    public AtomicJsonFileStore(
        string filePath,
        JsonTypeInfo<T> typeInfo,
        Func<T> defaultFactory,
        Func<CancellationToken, Task<T>>? rebuild = null,
        Func<T, bool>? isValid = null)
    {
        _rebuild = rebuild;
        _isValid = isValid;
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
        if (_rebuild is not null)
        {
            return await this.LoadStrictAsync(_rebuild, ct).ConfigureAwait(false);
        }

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

    private async Task<T> LoadStrictAsync(Func<CancellationToken, Task<T>> rebuild, CancellationToken ct)
    {
        byte[] jsonBytes;
        try
        {
            jsonBytes = await File.ReadAllBytesAsync(_filePath, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return _defaultFactory();
        }

        T? loaded = null;
        try
        {
            loaded = JsonSerializer.Deserialize(jsonBytes, _typeInfo);
        }
        catch (JsonException)
        {
            // Damaged: rebuilt below.
        }

        if (loaded is not null && (_isValid is null || _isValid(loaded)))
        {
            return loaded;
        }

        // Rebuild first: when that fails, the file stays as it is. A copy, so that no interruption leaves the file absent.
        T rebuilt = await rebuild(ct).ConfigureAwait(false);
        File.Copy(_filePath, _filePath + ".damaged", overwrite: true);
        await this.WriteUnsafeAsync(rebuilt, ct).ConfigureAwait(false);
        return rebuilt;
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
            FileStream stream = new(tempPath, FileMode.Create, FileAccess.Write);
            await using (stream.ConfigureAwait(false))
            {
                await stream.WriteAsync(jsonBytes, ct).ConfigureAwait(false);
#pragma warning disable CA1849 // FileStream.FlushAsync cannot request an fsync; only Flush(bool) can.
                stream.Flush(flushToDisk: true);
#pragma warning restore CA1849
            }

            File.Move(tempPath, _filePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Keep UI responsive even if local app-data folder is read-only.
        }
    }
}
