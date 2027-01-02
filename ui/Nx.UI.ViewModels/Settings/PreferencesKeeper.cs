// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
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

    // What the file holds, as far as this keeper knows: a write is made only for something else.
    private UserPreferences _written;

    /// <summary>Initializes a new <see cref="PreferencesKeeper"/>.</summary>
    /// <param name="store">Where the preferences are written.</param>
    /// <param name="startsWithSystemByDefault">Whether the platform starts the app with the system until the member chooses.</param>
    public PreferencesKeeper(IUserPreferencesStore store, bool startsWithSystemByDefault)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _startsWithSystemByDefault = startsWithSystemByDefault;
        this.Current = this.Completed(new UserPreferences());
        _written = this.Current;
    }

    /// <summary>The preferences as they are now; defaults and the changes made so far until they are loaded.</summary>
    public UserPreferences Current { get; private set; }

    /// <summary>
    /// Raised after a change that no settings page made and that the app follows: a view of the customers section, or
    /// the last sign-in. Not raised before the load, whose caller tells the app everything: until then <see cref="Current"/>
    /// holds defaults.
    /// </summary>
    public event Action<UserPreferences>? Changed;

    /// <summary>Whether the stored preferences were loaded.</summary>
    public bool IsLoaded { get; private set; }

    /// <summary>
    /// Loads the stored preferences and lays the changes made meanwhile over them; they are written where they say
    /// something the file does not.
    /// </summary>
    public async Task LoadAsync()
    {
        UserPreferences stored = await _store.LoadAsync().ConfigureAwait(true);
        UserPreferences loaded = stored;
        foreach (Func<UserPreferences, UserPreferences> change in _changedBeforeLoad)
        {
            loaded = change(loaded);
        }

        _changedBeforeLoad.Clear();
        this.IsLoaded = true;
        this.Current = this.Completed(loaded);
        _written = this.Completed(stored);
        if (SaysTheSame(this.Current, _written))
        {
            // A last sign-in the file keeps although it says to remember none goes with the next write, not at start.
            _written = _written with
            {
                LastServerHost = stored.LastServerHost ?? string.Empty,
                LastOrganizationSlug = stored.LastOrganizationSlug ?? string.Empty,
                LastEmail = stored.LastEmail ?? string.Empty,
            };
        }
        else
        {
            this.WriteWhatDiffers();
        }
    }

    /// <summary>Applies <paramref name="change"/> and writes the result, unless the file holds it already.</summary>
    public void Update(Func<UserPreferences, UserPreferences> change)
    {
        this.Keep(change);
        if (this.IsLoaded)
        {
            this.WriteWhatDiffers();
        }
    }

    /// <summary>The scope key of the account shown last, as stored; empty when none.</summary>
    public async Task<string> ReadShownAccountAsync()
    {
        UserPreferences stored = await _store.LoadAsync().ConfigureAwait(false);
        return stored.LastShownScopeKey ?? string.Empty;
    }

    /// <summary>Stores <paramref name="scopeKey"/> as the account shown last.</summary>
    public void RememberShownAccount(string scopeKey)
    {
        if (!string.Equals(this.Current.LastShownScopeKey, scopeKey, StringComparison.Ordinal))
        {
            this.Update(p => p with { LastShownScopeKey = scopeKey });
        }
    }

    /// <summary>Removes <paramref name="scopeKey"/> when it is stored as the account shown last.</summary>
    public void ForgetShownAccount(string scopeKey)
    {
        // Before the load the stored key is in the file only, so the removal waits for it.
        if (!this.IsLoaded)
        {
            this.Keep(p => string.Equals(p.LastShownScopeKey, scopeKey, StringComparison.Ordinal)
                ? p with { LastShownScopeKey = string.Empty }
                : p);
        }
        else if (string.Equals(this.Current.LastShownScopeKey, scopeKey, StringComparison.Ordinal))
        {
            this.Update(static p => p with { LastShownScopeKey = string.Empty });
        }
    }

    /// <summary>Keeps what an account chose in the customers section: the board, the list, or all customers for none.</summary>
    public void RememberCustomerView(string scopeKey, bool? board)
        => this.ChangeAndTell(p => WithCustomerView(p, scopeKey, choice => board is { } shown
            ? choice with { Board = shown, Book = false }
            : choice with { Book = true }));

    /// <summary>Keeps the pipeline an account looks at, and whether its list shows that one alone.</summary>
    public void RememberCustomerPipeline(string scopeKey, Guid pipelineId, bool onePipelineList)
        => this.ChangeAndTell(p => WithCustomerView(
            p, scopeKey, choice => choice with { PipelineId = pipelineId, OnePipelineList = onePipelineList }));

    /// <summary>Removes the choices of an account, when the member is no longer signed in.</summary>
    public void ForgetCustomerView(string scopeKey)
    {
        // Before the load the choices are in the file only, so the removal is kept whether or not one is held here.
        if (!this.IsLoaded || this.Current.CustomerViewChoices.ContainsKey(scopeKey))
        {
            this.ChangeAndTell(p => WithCustomerView(p, scopeKey, static _ => new CustomerViewChoice()));
        }
    }

    /// <summary>Returns <see langword="true"/> the first time ever, when the member is to be told that the app keeps running.</summary>
    public bool TakeKeepsRunningHint()
    {
        if (this.Current.KnowsItKeepsRunning)
        {
            return false;
        }

        this.Update(static p => p with { KnowsItKeepsRunning = true });
        return true;
    }

    /// <summary>Records the most recent sign-in host, organization, and email when remembered sign-in is enabled.</summary>
    public void RecordLastSignIn(string serverHost, string organizationSlug, string email)
    {
        string host = (serverHost ?? string.Empty).Trim();
        string slug = (organizationSlug ?? string.Empty).Trim();
        string address = (email ?? string.Empty).Trim();

        // The file may say not to remember when the preferences, not loaded yet, still say to.
        this.ChangeAndTell(p => p.RememberLastSignIn
            ? p with { LastServerHost = host, LastOrganizationSlug = slug, LastEmail = address }
            : p with { LastServerHost = string.Empty, LastOrganizationSlug = string.Empty, LastEmail = string.Empty });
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

    private void WriteWhatDiffers()
    {
        if (!SaysTheSame(this.Current, _written))
        {
            _written = this.Current;
            _ = _store.SaveAsync(this.Current);
        }
    }

    // A record compares its dictionary by reference, so that one is compared by its entries.
    private static bool SaysTheSame(UserPreferences one, UserPreferences other)
        => one with { CustomerViewChoices = other.CustomerViewChoices } == other
            && one.CustomerViewChoices.Count == other.CustomerViewChoices.Count
            && !one.CustomerViewChoices.Except(other.CustomerViewChoices).Any();

    private void ChangeAndTell(Func<UserPreferences, UserPreferences> change)
    {
        this.Update(change);
        if (this.IsLoaded)
        {
            this.Changed?.Invoke(this.Current);
        }
    }

    // An account that has chosen nothing has no entry.
    private static UserPreferences WithCustomerView(
        UserPreferences preferences, string scopeKey, Func<CustomerViewChoice, CustomerViewChoice> change)
    {
        Dictionary<string, CustomerViewChoice> choices = new(preferences.CustomerViewChoices);
        CustomerViewChoice choice = change(choices.GetValueOrDefault(scopeKey) ?? new CustomerViewChoice());
        if (choice == new CustomerViewChoice())
        {
            _ = choices.Remove(scopeKey);
        }
        else
        {
            choices[scopeKey] = choice;
        }

        return preferences with { CustomerViewChoices = choices };
    }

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
