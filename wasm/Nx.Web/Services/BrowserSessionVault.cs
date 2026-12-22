// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.JSInterop;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.Services;

/// <summary>
/// <see cref="ISessionVault"/> over <c>wwwroot/js/session.js</c>: <c>localStorage</c> when remembered, <c>sessionStorage</c> otherwise.
/// </summary>
internal sealed class BrowserSessionVault(IJSRuntime js, ServerSelection selection) : ISessionVault
{
    public async ValueTask<VaultEntry?> ReadAsync()
    {
        string? raw = await js.InvokeAsync<string?>("nxSession.read", selection.HostKey).ConfigureAwait(false);
        if (string.IsNullOrEmpty(raw) || raw.Length < 2)
        {
            return null;
        }

        try
        {
            VaultEntry? entry = JsonSerializer.Deserialize(raw[1..], VaultJsonContext.Default.VaultEntry);
            return entry is null ? null : entry with { Persistent = raw[0] == 'L' };
        }
        catch (JsonException)
        {
            // A corrupt entry is useless; drop it so the next visit starts at the sign-in form.
            await this.ClearAsync().ConfigureAwait(false);
            return null;
        }
    }

    public async ValueTask<bool> WriteAsync(VaultEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        string json = JsonSerializer.Serialize(entry, VaultJsonContext.Default.VaultEntry);
        try
        {
            return await js.InvokeAsync<bool>("nxSession.write", json, entry.Persistent, selection.HostKey).ConfigureAwait(false);
        }
        catch (JSException)
        {
            return false;
        }
    }

    public async ValueTask ClearAsync()
    {
        try
        {
            await js.InvokeVoidAsync("nxSession.clear", selection.HostKey).ConfigureAwait(false);
        }
        catch (JSException)
        {
            // Best effort: a failed clear leaves the entry for the next visit to reject.
        }
    }

    public async ValueTask<Guid> GetOrCreateDeviceIdAsync()
    {
        string? stored = await js.InvokeAsync<string?>("nxSession.getDevice").ConfigureAwait(false);
        if (Guid.TryParse(stored, out Guid existing) && existing != Guid.Empty)
        {
            return existing;
        }

        string winner = await js
            .InvokeAsync<string>("nxSession.setDeviceIfAbsent", Guid.CreateVersion7().ToString())
            .ConfigureAwait(false);
        return Guid.TryParse(winner, out Guid created) ? created : Guid.CreateVersion7();
    }

    public IDisposable SubscribeChanges(Action<bool> entryRemoved)
    {
        ArgumentNullException.ThrowIfNull(entryRemoved);
        StorageListener listener = new(entryRemoved);
        DotNetObjectReference<StorageListener> reference = DotNetObjectReference.Create(listener);
        _ = js.InvokeVoidAsync("nxSession.subscribe", reference, selection.HostKey).AsTask();
        return new Subscription(js, reference);
    }

    internal sealed class StorageListener(Action<bool> callback)
    {
        [JSInvokable]
        public void OnEntryRemoved() => callback(true);

        [JSInvokable]
        public void OnEntryChanged() => callback(false);
    }

    private sealed class Subscription(IJSRuntime js, DotNetObjectReference<StorageListener> reference) : IDisposable
    {
        public void Dispose()
        {
            _ = js.InvokeVoidAsync("nxSession.unsubscribe").AsTask();
            reference.Dispose();
        }
    }
}
