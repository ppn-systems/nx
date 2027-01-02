// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Storage;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;

namespace Nx.UI.Storage.Preferences;

/// <summary>
/// Native AOT-safe JSON file store for <see cref="UserPreferences"/> using <see cref="UserPreferencesJsonContext"/>.
/// </summary>
public sealed class JsonFileUserPreferencesStore : IUserPreferencesStore
{
    private readonly string _filePath;
    private readonly AtomicJsonFileStore<UserPreferences> _store;

    /// <summary>Initializes a new <see cref="JsonFileUserPreferencesStore"/>.</summary>
    public JsonFileUserPreferencesStore(string? filePath = null)
    {
        _filePath = string.IsNullOrWhiteSpace(filePath)
            ? ClientStoragePaths.PreferencesFilePath
            : filePath;

        _store = new AtomicJsonFileStore<UserPreferences>(
            _filePath,
            UserPreferencesJsonContext.Default.UserPreferences,
            static () => new UserPreferences(),
            // A file that is there but says nothing must not open what the member may have closed.
            unreadableFactory: static () => new UserPreferences { LockOnIdle = true, HideMessageInNotification = true });
    }

    /// <inheritdoc />
    public async Task<UserPreferences> LoadAsync(CancellationToken ct = default)
        => WithoutTheOldDefault(await _store.LoadAsync(ct).ConfigureAwait(false));

    /// <inheritdoc />
    public Task SaveAsync(UserPreferences preferences, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        return _store.SaveAsync(preferences with { IsThemeChosen = true }, ct);
    }

    /// <summary>
    /// The stored theme, read at once so that the first frame of a start already has it. A file that is missing, damaged
    /// or locked gives <see cref="ThemePreference.System"/>.
    /// </summary>
    public ThemePreference ReadTheme()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return ThemePreference.System;
            }

            UserPreferences? stored = JsonSerializer.Deserialize(
                File.ReadAllBytes(_filePath), UserPreferencesJsonContext.Default.UserPreferences);
            return stored is null ? ThemePreference.System : WithoutTheOldDefault(stored).Theme;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return ThemePreference.System;
        }
    }

    private static UserPreferences WithoutTheOldDefault(UserPreferences stored)
        => stored is { IsThemeChosen: false, Theme: ThemePreference.Dark }
            ? stored with { Theme = ThemePreference.System }
            : stored;
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(UserPreferences))]
internal sealed partial class UserPreferencesJsonContext : JsonSerializerContext;
