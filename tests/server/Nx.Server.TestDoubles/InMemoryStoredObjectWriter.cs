// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Storage;
using Nx.Domain.Identifiers;

namespace Nx.Server.TestDoubles;

/// <summary>In-memory <see cref="IStoredObjectWriter"/> recording written objects by key (a repeated key overwrites).</summary>
public sealed class InMemoryStoredObjectWriter : IStoredObjectWriter
{
    private readonly ConcurrentDictionary<string, byte[]> _objects = new(StringComparer.Ordinal);

    /// <summary>Gets or sets whether <see cref="PutAsync"/> succeeds.</summary>
    public bool PutSucceeds { get; set; } = true;

    /// <summary>Gets or sets whether <see cref="PresignDownloadAsync"/> returns a URL.</summary>
    public bool PresignSucceeds { get; set; } = true;

    /// <summary>Gets or sets a hook awaited just before a PUT stores its bytes (used to inject a concurrent event).</summary>
    public Func<Task>? BeforeStore { get; set; }

    /// <summary>Gets the number of distinct object keys stored.</summary>
    public int KeyCount => _objects.Count;

    /// <summary>Gets the number of PUT calls that stored bytes.</summary>
    public int PutCount { get; private set; }

    /// <summary>Returns the bytes stored under <paramref name="objectKey"/>, or null.</summary>
    public byte[]? Get(string objectKey) => _objects.TryGetValue(objectKey, out byte[]? bytes) ? bytes : null;

    /// <inheritdoc />
    public async Task<bool> PutAsync(OrganizationId organizationId, StorageObjectId objectId, string objectKey, string contentType, Stream content, long length, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (!this.PutSucceeds)
        {
            return false;
        }

        if (this.BeforeStore is { } hook)
        {
            await hook().ConfigureAwait(false);
        }

        using MemoryStream copy = new();
        await content.CopyToAsync(copy, ct).ConfigureAwait(false);
        _objects[objectKey] = copy.ToArray();
        this.PutCount++;
        return true;
    }

    /// <inheritdoc />
    public Task<string?> PresignDownloadAsync(OrganizationId organizationId, StorageObjectId objectId, string objectKey, string contentType, long sizeBytes, CancellationToken ct)
        => Task.FromResult<string?>(this.PresignSucceeds ? "https://objects.test/" + objectKey + "?sig=test" : null);
}
