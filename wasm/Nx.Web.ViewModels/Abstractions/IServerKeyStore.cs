// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading.Tasks;

namespace Nx.Web.ViewModels.Abstractions;

/// <summary>
/// Remembers the server public key the user confirmed, keyed by the lower-cased <c>host:port</c> of the WebSocket URL.
/// Only the 64-hex public key is stored; never a password or message text.
/// </summary>
public interface IServerKeyStore
{
    /// <summary>Returns the stored key for <paramref name="serverKey"/>, or null when none.</summary>
    ValueTask<string?> GetAsync(string serverKey);

    /// <summary>Stores <paramref name="publicKeyHex"/>; returns false when browser storage refused it.</summary>
    ValueTask<bool> SaveAsync(string serverKey, string publicKeyHex);

    /// <summary>Removes the stored key for <paramref name="serverKey"/>.</summary>
    ValueTask ForgetAsync(string serverKey);
}
