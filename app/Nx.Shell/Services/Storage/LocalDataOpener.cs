// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Shell.Services.Session;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Storage.LocalStore.ScopeKeys;

namespace Nx.Shell.Services.Storage;

/// <summary>
/// Opens an account's local data with the server's value and follows the stores that are open, so that they can be
/// checkpointed. Without <paramref name="files"/> there is no key file and no folder.
/// </summary>
internal sealed class LocalDataOpener(FileScopeKeyStore? files)
{
    // The stores on this device that are open now.
    private readonly ConcurrentDictionary<LocalWorkspaceStore, byte> _openStores = new();

    // Only ever with the server's value: without it the key file gives nothing and no new key is made.
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The store transfers to the session that opened it.")]
    internal async Task<OpenedLocalData> OpenLocalStoreAsync(string scopeKey, bool byHand, byte[] share, CancellationToken ct)
    {
        byte[]? key = null;
        IDisposable? lease = null;
        try
        {
            lease = files?.Unlock(scopeKey, share);
            if (byHand && files is not null)
            {
                await files.SetAsideUnreadableAsync(scopeKey, ct).ConfigureAwait(false);
            }

            if (files is not null)
            {
                key = await files.GetOrCreateDatabaseKeyAsync(scopeKey, ct).ConfigureAwait(false);
            }

            LocalWorkspaceStore store = await LocalWorkspaceStore
                .OpenOnDiskAsync(scopeKey, files?.GetStoreDirectory(scopeKey), databaseKey: key, mediaDirectory: files?.GetMediaDirectory(scopeKey), ct: ct)
                .ConfigureAwait(false);
            this.Follow(store);
            return new OpenedLocalData(store, lease);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A corrupt or locked cache file must never block sign-in.
            return new OpenedLocalData(LocalWorkspaceStore.OpenInMemory(scopeKey), lease);
        }
        catch
        {
            lease?.Dispose();
            throw;
        }
        finally
        {
            if (key is not null)
            {
                System.Security.Cryptography.CryptographicOperations.ZeroMemory(key);
            }
        }
    }

    private void Follow(LocalWorkspaceStore store)
    {
        _openStores[store] = 0;
        _ = store.Closed.ContinueWith(
            _ => _openStores.TryRemove(store, out byte _),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    /// <summary>
    /// The app leaves the front or ends: each open store folds its log in when a removal waits or much was written. A
    /// store tries a failed checkpoint again by itself, so the task does not fail.
    /// </summary>
    public Task CheckpointOpenStoresAsync()
        => Task.WhenAll(_openStores.Keys.Select(static store => store.CheckpointWhenLeftAsync()));
}
