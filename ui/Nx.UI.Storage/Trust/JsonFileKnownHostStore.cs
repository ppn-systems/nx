// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.SignIn.Abstractions;
using Nx.UI.Core.Storage;

namespace Nx.UI.Storage.Trust;

/// <summary>
/// Native AOT-safe JSON file store for <see cref="KnownHostRecord"/> entries.
/// </summary>
public sealed class JsonFileKnownHostStore : IKnownHostStore
{
    private readonly AtomicJsonFileStore<List<KnownHostRecord>> _store;

    /// <summary>Initializes a new <see cref="JsonFileKnownHostStore"/>.</summary>
    public JsonFileKnownHostStore(string? filePath = null)
    {
        string resolvedPath = string.IsNullOrWhiteSpace(filePath)
            ? ClientStoragePaths.KnownHostsFilePath
            : filePath;

        _store = new AtomicJsonFileStore<List<KnownHostRecord>>(
            resolvedPath,
            KnownHostStoreJsonContext.Default.ListKnownHostRecord,
            static () => [],
            this.RebuildAsync,
            static records => records.TrueForAll(static record =>
                record is not null
                && !string.IsNullOrEmpty(record.HostKey)
                && !string.IsNullOrEmpty(record.WebSocketUrl)
                && !string.IsNullOrEmpty(record.PublicKeyHex)));
    }

    /// <summary>
    /// Reads the pins the member confirmed from somewhere else, to rebuild a damaged file. It throws when that source
    /// cannot be read now, and then nothing is overwritten. Without it a damaged file is replaced by an empty list.
    /// </summary>
    public Func<CancellationToken, Task<IReadOnlyList<KnownHostRecord>>>? ReadConfirmedPins { get; set; }

    private async Task<List<KnownHostRecord>> RebuildAsync(CancellationToken ct)
        => this.ReadConfirmedPins is { } read ? [.. await read(ct).ConfigureAwait(false)] : [];

    /// <inheritdoc />
    public async Task<KnownHostRecord?> GetAsync(string hostKey, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(hostKey))
        {
            return null;
        }

        string trimmed = hostKey.Trim();
        List<KnownHostRecord> records = await _store.LoadAsync(ct).ConfigureAwait(false);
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

        return _store.MutateAsync(
            records =>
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
            },
            ct);
    }

    /// <inheritdoc />
    public Task RemoveAsync(string hostKey, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(hostKey))
        {
            return Task.CompletedTask;
        }

        string trimmed = hostKey.Trim();
        return _store.MutateAsync(
            records =>
            {
                for (int i = records.Count - 1; i >= 0; i--)
                {
                    if (string.Equals(records[i].HostKey, trimmed, StringComparison.OrdinalIgnoreCase))
                    {
                        records.RemoveAt(i);
                    }
                }
            },
            ct);
    }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(List<KnownHostRecord>))]
internal sealed partial class KnownHostStoreJsonContext : JsonSerializerContext;
