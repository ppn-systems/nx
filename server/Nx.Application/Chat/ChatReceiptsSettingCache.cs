// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Identity;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Application.Chat;

/// <summary>
/// Process-local, per-organization cache of the organization chat-receipts setting for the typing hot path.
/// Entries expire after a short time to live and are dropped explicitly by <see cref="Invalidate"/> when the setting is written.
/// An unknown organization is never cached (fail closed).
/// </summary>
public sealed class ChatReceiptsSettingCache
{
    /// <summary>The default time to live of a cached entry.</summary>
    public static readonly TimeSpan DefaultTimeToLive = TimeSpan.FromSeconds(30);

    private readonly IOrganizationStore _store;
    private readonly TimeProvider _time;
    private readonly TimeSpan _timeToLive;
    private readonly ConcurrentDictionary<OrganizationId, Entry> _entries = new();
    private readonly Lock _gate = new();
    private long _generation;

    /// <summary>Initializes a new <see cref="ChatReceiptsSettingCache"/>.</summary>
    public ChatReceiptsSettingCache(IOrganizationStore store, TimeProvider time, TimeSpan timeToLive)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeToLive, TimeSpan.Zero);

        this._store = store;
        this._time = time;
        this._timeToLive = timeToLive;
    }

    /// <summary>Returns whether chat receipts are enabled for <paramref name="organizationId"/>; <see langword="false"/> when the organization is unknown.</summary>
    public async ValueTask<bool> IsEnabledAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        if (this._entries.TryGetValue(organizationId, out Entry cached) && cached.ExpiresAt > this._time.GetUtcNow())
        {
            return cached.Enabled;
        }

        long generation;
        lock (this._gate)
        {
            generation = this._generation;
        }

        OrganizationRecord? organization = await this._store.GetOrganizationAsync(organizationId, ct).ConfigureAwait(false);
        if (organization is null)
        {
            return false;
        }

        bool enabled = organization.ChatReceiptsEnabled;
        lock (this._gate)
        {
            // Check and insert are atomic with respect to Invalidate, so a stale read can never be cached after an invalidation.
            if (this._generation == generation)
            {
                this._entries[organizationId] = new Entry(enabled, this._time.GetUtcNow() + this._timeToLive);
            }
        }

        return enabled;
    }

    /// <summary>Drops the cached entry of <paramref name="organizationId"/> and prevents in-flight reads from repopulating it.</summary>
    public void Invalidate(OrganizationId organizationId)
    {
        lock (this._gate)
        {
            this._generation++;
            _ = this._entries.TryRemove(organizationId, out _);
        }
    }

    private readonly record struct Entry(bool Enabled, DateTimeOffset ExpiresAt);
}
