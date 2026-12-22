// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading.Tasks;

namespace Nx.Web.ViewModels.Abstractions;

/// <summary>
/// Remembers the server address the user typed (the normalised WebSocket URL only; it is not a secret).
/// </summary>
public interface IServerChoiceStore
{
    /// <summary>Returns the stored server URL, or null when none.</summary>
    ValueTask<string?> GetAsync();

    /// <summary>Stores <paramref name="webSocketUrl"/>; returns false when browser storage refused it.</summary>
    ValueTask<bool> SaveAsync(string webSocketUrl);

    /// <summary>Removes the stored server URL.</summary>
    ValueTask ClearAsync();
}
