// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;

namespace Nx.UI.Core.Trust;

/// <summary>
/// Native AOT-safe JSON file store for <see cref="KnownHostRecord"/> entries.
/// </summary>
public sealed class JsonFileKnownHostStore : IKnownHostStore
{
    private readonly string _filePath;
    private readonly Lock _sync = new();
    private Task _writeQueue = Task.CompletedTask;

    /// <summary>Initializes a new <see cref="JsonFileKnownHostStore"/>.</summary>
    public JsonFileKnownHostStore(string? filePath = null)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            string baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            _filePath = Path.Combine(baseDir, "PPNSystems", "Nx", "known_hosts.json");
        }
        else
        {
            _filePath = filePath;
        }
    }

    /// <inheritdoc />
    public async Task<KnownHostRecord?> GetAsync(string hostKey, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(hostKey))
        {
            return null;
        }

        string trimmed = hostKey.Trim();
        List<KnownHostRecord> records = await this.LoadAllAsync(ct).ConfigureAwait(false);
        for (int i = 0; i < records.Count; i++)
        {
            if (string.Equals(records[i].HostKey, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return records[i];
            }
        }

        return null;
    }

    /// <inheritdoc />
    public Task SaveAsync(KnownHostRecord record, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(record);

        return this.EnqueueWriteAsync(records =>
        {
            string trimmed = record.HostKey.Trim();
            KnownHostRecord normalized = record with { HostKey = trimmed };
            for (int i = 0; i < records.Count; i++)
            {
                if (string.Equals(records[i].HostKey, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    records[i] = normalized;
                    return;
                }
            }

            records.Add(normalized);
        }, ct);
    }

    /// <inheritdoc />
    public Task RemoveAsync(string hostKey, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(hostKey))
        {
            return Task.CompletedTask;
        }

        string trimmed = hostKey.Trim();
        return this.EnqueueWriteAsync(records =>
        {
            for (int i = records.Count - 1; i >= 0; i--)
            {
                if (string.Equals(records[i].HostKey, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    records.RemoveAt(i);
                }
            }
        }, ct);
    }

    private Task EnqueueWriteAsync(Action<List<KnownHostRecord>> mutate, CancellationToken ct)
    {
        lock (_sync)
        {
            Task next = _writeQueue.ContinueWith(
                _ => this.MutateAndPersistAsync(mutate, ct),
                ct,
                TaskContinuationOptions.None,
                TaskScheduler.Default).Unwrap();
            _writeQueue = next;
            return next;
        }
    }

    private async Task MutateAndPersistAsync(Action<List<KnownHostRecord>> mutate, CancellationToken ct)
    {
        List<KnownHostRecord> records = await this.LoadAllAsync(ct).ConfigureAwait(false);
        mutate(records);

        try
        {
            string? directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(directory))
            {
                _ = Directory.CreateDirectory(directory);
            }

            byte[] jsonBytes = JsonSerializer.SerializeToUtf8Bytes(
                records,
                KnownHostStoreJsonContext.Default.ListKnownHostRecord);

            string tempPath = _filePath + ".tmp";
            await File.WriteAllBytesAsync(tempPath, jsonBytes, ct).ConfigureAwait(false);
            File.Move(tempPath, _filePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Keep UI responsive even if local app-data folder is read-only.
        }
    }

    private async Task<List<KnownHostRecord>> LoadAllAsync(CancellationToken ct)
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return [];
            }

            byte[] jsonBytes = await File.ReadAllBytesAsync(_filePath, ct).ConfigureAwait(false);
            List<KnownHostRecord>? loaded = JsonSerializer.Deserialize(
                jsonBytes,
                KnownHostStoreJsonContext.Default.ListKnownHostRecord);

            return loaded ?? [];
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(List<KnownHostRecord>))]
internal sealed partial class KnownHostStoreJsonContext : JsonSerializerContext;
