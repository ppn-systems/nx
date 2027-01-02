// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;

namespace Nx.UI.ViewModels.Settings;

/// <summary>
/// Holds the preferences and writes them. Every write is <see cref="Current"/> with one change laid over it, so what a
/// change does not name is kept as it is.
/// </summary>
public sealed class PreferencesKeeper
{
    private readonly IUserPreferencesStore _store;
    private readonly bool _startsWithSystemByDefault;

    // Until the stored preferences are loaded these are defaults, and saving them would replace the file.
    // What is changed meanwhile waits here, to be laid over the loaded values.
    private readonly List<Func<UserPreferences, UserPreferences>> _changedBeforeLoad = [];

    /// <summary>Initializes a new <see cref="PreferencesKeeper"/>.</summary>
    /// <param name="store">Where the preferences are written.</param>
    /// <param name="startsWithSystemByDefault">Whether the platform starts the app with the system until the member chooses.</param>
    public PreferencesKeeper(IUserPreferencesStore store, bool startsWithSystemByDefault)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _startsWithSystemByDefault = startsWithSystemByDefault;
        this.Current = this.Completed(new UserPreferences());
    }

    /// <summary>The preferences as they are now; defaults and the changes made so far until they are loaded.</summary>
    public UserPreferences Current { get; private set; }

    /// <summary>Whether the stored preferences were loaded.</summary>
    public bool IsLoaded { get; private set; }

    /// <summary>Loads the stored preferences and lays the changes made meanwhile over them, which are then written.</summary>
    public async Task LoadAsync()
    {
        UserPreferences loaded = await _store.LoadAsync().ConfigureAwait(true);
        bool changedMeanwhile = _changedBeforeLoad.Count > 0;
        foreach (Func<UserPreferences, UserPreferences> change in _changedBeforeLoad)
        {
            loaded = change(loaded);
        }

        _changedBeforeLoad.Clear();
        this.IsLoaded = true;
        this.Current = this.Completed(loaded);
        if (changedMeanwhile)
        {
            _ = _store.SaveAsync(this.Current);
        }
    }

    /// <summary>Applies <paramref name="change"/> and writes the result.</summary>
    public void Update(Func<UserPreferences, UserPreferences> change)
    {
        this.Keep(change);
        if (this.IsLoaded)
        {
            _ = _store.SaveAsync(this.Current);
        }
    }

    /// <summary>Applies <paramref name="change"/> without a write of its own: it goes to the file with the next one.</summary>
    internal void Keep(Func<UserPreferences, UserPreferences> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        this.Current = change(this.Current);
        if (!this.IsLoaded)
        {
            _changedBeforeLoad.Add(change);
        }
    }

    /// <summary>The key of a shortcut as it is stored: one upper-case character, <paramref name="fallback"/> for none.</summary>
    internal static string ShortcutKey(string? key, string fallback)
        => string.IsNullOrWhiteSpace(key) ? fallback : key.Trim().ToUpperInvariant()[..1];

    // What a file may leave out or keep although it must not be used.
    private UserPreferences Completed(UserPreferences preferences)
        => preferences with
        {
            StartsWithSystem = preferences.StartsWithSystem ?? _startsWithSystemByDefault,
            QuickSearchKey = ShortcutKey(preferences.QuickSearchKey, "K"),
            CaptureWindowKey = ShortcutKey(preferences.CaptureWindowKey, "S"),
            CaptureCleanKey = ShortcutKey(preferences.CaptureCleanKey, "A"),
            LastServerHost = preferences.RememberLastSignIn ? preferences.LastServerHost : string.Empty,
            LastOrganizationSlug = preferences.RememberLastSignIn ? preferences.LastOrganizationSlug : string.Empty,
            LastEmail = preferences.RememberLastSignIn ? preferences.LastEmail : string.Empty,
            LastShownScopeKey = preferences.LastShownScopeKey ?? string.Empty,
        };
}
