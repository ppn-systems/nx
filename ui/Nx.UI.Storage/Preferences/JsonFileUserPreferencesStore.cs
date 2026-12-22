// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Core.Storage;

namespace Nx.UI.Storage.Preferences;

/// <summary>
/// Native AOT-safe JSON file store for <see cref="UserPreferences"/> using <see cref="UserPreferencesJsonContext"/>.
/// </summary>
public sealed class JsonFileUserPreferencesStore : IUserPreferencesStore
{
    private readonly AtomicJsonFileStore<UserPreferences> _store;

    /// <summary>Initializes a new <see cref="JsonFileUserPreferencesStore"/>.</summary>
    public JsonFileUserPreferencesStore(string? filePath = null)
    {
        string resolvedPath = string.IsNullOrWhiteSpace(filePath)
            ? ClientStoragePaths.PreferencesFilePath
            : filePath;

        _store = new AtomicJsonFileStore<UserPreferences>(
            resolvedPath,
            UserPreferencesJsonContext.Default.UserPreferences,
            static () => new UserPreferences());
    }

    /// <inheritdoc />
    public Task<UserPreferences> LoadAsync(CancellationToken ct = default)
        => _store.LoadAsync(ct);

    /// <inheritdoc />
    public Task SaveAsync(UserPreferences preferences, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        return _store.SaveAsync(preferences, ct);
    }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(UserPreferences))]
internal sealed partial class UserPreferencesJsonContext : JsonSerializerContext;
