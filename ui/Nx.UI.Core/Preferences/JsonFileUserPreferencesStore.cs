// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Preferences;

/// <summary>
/// Native AOT-safe JSON file store for <see cref="UserPreferences"/> using <see cref="UserPreferencesJsonContext"/>.
/// </summary>
public sealed class JsonFileUserPreferencesStore : IUserPreferencesStore
{
    private readonly string _filePath;
    private readonly Lock _sync = new();
    private Task _saveQueue = Task.CompletedTask;

    /// <summary>Initializes a new <see cref="JsonFileUserPreferencesStore"/>.</summary>
    public JsonFileUserPreferencesStore(string? filePath = null)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            string baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            _filePath = Path.Combine(baseDir, "PPNSystems", "Nx", "preferences.json");
        }
        else
        {
            _filePath = filePath;
        }
    }

    /// <inheritdoc />
    public async Task<UserPreferences> LoadAsync(CancellationToken ct = default)
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return new UserPreferences();
            }

            byte[] jsonBytes = await File.ReadAllBytesAsync(_filePath, ct).ConfigureAwait(false);
            UserPreferences? loaded = JsonSerializer.Deserialize(
                jsonBytes,
                UserPreferencesJsonContext.Default.UserPreferences);

            return loaded ?? new UserPreferences();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return new UserPreferences();
        }
    }

    /// <inheritdoc />
    public Task SaveAsync(UserPreferences preferences, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(preferences);

        lock (_sync)
        {
            Task next = _saveQueue.ContinueWith(
                _ => this.WriteCoreAsync(preferences, ct),
                ct,
                TaskContinuationOptions.None,
                TaskScheduler.Default).Unwrap();
            _saveQueue = next;
            return next;
        }
    }

    private async Task WriteCoreAsync(UserPreferences preferences, CancellationToken ct)
    {
        try
        {
            string? directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(directory))
            {
                _ = Directory.CreateDirectory(directory);
            }

            byte[] jsonBytes = JsonSerializer.SerializeToUtf8Bytes(
                preferences,
                UserPreferencesJsonContext.Default.UserPreferences);

            string tempPath = _filePath + ".tmp";
            await File.WriteAllBytesAsync(tempPath, jsonBytes, ct).ConfigureAwait(false);
            File.Move(tempPath, _filePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Keep UI responsive even if local app-data folder is read-only.
        }
    }
}
