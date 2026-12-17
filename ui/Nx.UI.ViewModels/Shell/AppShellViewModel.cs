// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Preferences;
using Nx.UI.Core.Services;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Onboarding;
using Nx.UI.ViewModels.Settings;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.ViewModels.Shell;

/// <summary>
/// Top-level application ViewModel managing isolated <see cref="WorkspaceViewModel"/> scopes,
/// the Choose-Server / SSH TOFU / Sign-In screen, global unread badges, theme preference, and localization.
/// </summary>
public sealed partial class AppShellViewModel : ObservableObject, IAsyncDisposable
{
    private readonly IUIDispatcher _dispatcher;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly Dictionary<string, WorkspaceViewModel> _scopes = new(StringComparer.Ordinal);
    private bool _disposed;

    /// <summary>Initializes a new <see cref="AppShellViewModel"/>.</summary>
    public AppShellViewModel(
        IUIDispatcher dispatcher,
        IServerConnectionGateway connectionGateway,
        LocalizationService localization,
        TimeProvider? time = null,
        IUserPreferencesStore? preferencesStore = null,
        IStorageUsageService? storageService = null)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(connectionGateway);
        ArgumentNullException.ThrowIfNull(localization);

        _dispatcher = dispatcher;
        _loc = localization;
        _time = time ?? TimeProvider.System;

        _loc.LocaleChanged += () =>
        {
            this.OnPropertyChanged(nameof(this.LocaleLabel));
            this.OnPropertyChanged(nameof(this.LocaleDisplayName));
            this.OnPropertyChanged(nameof(this.ThemeLabel));
        };

        this.ChooseServer = new ChooseServerViewModel(
            connectionGateway,
            _loc,
            this.AttachSessionAsync,
            this.OpenShowcaseAsync,
            this.CancelAddServer);

        this.Settings = new SettingsViewModel(
            _loc,
            preferencesStore ?? new InMemoryUserPreferencesStore(),
            storageService ?? new SimulatedStorageUsageService(_time),
            _time,
            () => Math.Max(0, _scopes.Count - 1),
            this.ShowAddServer,
            this.SignOutActiveScopeAsync,
            this.SyncActiveWorkspaceAsync);
        this.Settings.PreferencesChanged += this.OnPreferencesChanged;
    }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>Servers/accounts pinned on the navigation rail.</summary>
    public ObservableRangeList<ServerRailItemViewModel> Servers { get; } = [];

    /// <summary>Choose-Server, SSH TOFU, and Sign-In ViewModel.</summary>
    public ChooseServerViewModel ChooseServer { get; }

    /// <summary>Multi-category Settings modal ViewModel.</summary>
    public SettingsViewModel Settings { get; }

    /// <summary>Active workspace scope, or <see langword="null"/> when onboarding.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveAccountDisplayName))]
    [NotifyPropertyChangedFor(nameof(ActiveOrganizationName))]
    public partial WorkspaceViewModel? ActiveWorkspace { get; set; }

    /// <summary>True when showing the Choose-Server onboarding screen.</summary>
    [ObservableProperty]
    public partial bool IsShowingChooseServer { get; set; } = true;

    /// <summary>Selected Light/Dark/System theme preference.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ThemeLabel))]
    public partial ThemePreference ThemePreference { get; set; } = ThemePreference.Dark;

    /// <summary>Sum of priority unread badges across all active server scopes.</summary>
    [ObservableProperty]
    public partial int GlobalBadgeCount { get; set; }

    /// <summary>True when running in a desktop lifetime that supports quitting.</summary>
    [ObservableProperty]
    public partial bool CanQuit { get; set; }

    /// <summary>Optional desktop shutdown callback invoked by <see cref="QuitApplicationCommand"/>.</summary>
    public Action? QuitRequested { get; set; }

    /// <summary>Short label for the theme toggle button.</summary>
    public string ThemeLabel => this.ThemePreference switch
    {
        ThemePreference.System => _loc.Get("ThemeSystemLabel"),
        ThemePreference.Dark => _loc.Get("ThemeDarkLabel"),
        ThemePreference.Light => _loc.Get("ThemeLightLabel"),
        _ => _loc.Get("ThemeSystemLabel"),
    };

    /// <summary>Short label for the language toggle button.</summary>
    public string LocaleLabel => _loc.Locale == AppLocale.Vietnamese ? "VI" : "EN";

    /// <summary>Full localized name of the active language.</summary>
    public string LocaleDisplayName => _loc.Get("CurrentLanguageDisplayName");

    /// <summary>Display name of the signed-in user in the active workspace.</summary>
    public string ActiveAccountDisplayName => this.ActiveWorkspace?.Account.DisplayName ?? string.Empty;

    /// <summary>Organization name of the active workspace.</summary>
    public string ActiveOrganizationName => this.ActiveWorkspace?.Account.OrganizationName ?? string.Empty;

    /// <summary>Creates a ready-to-use shell with an optional pre-loaded Showcase workspace.</summary>
    public static AppShellViewModel CreateShowcaseShell(
        IUIDispatcher dispatcher,
        TimeProvider? time = null,
        bool startInWorkspace = true,
        IServerConnectionGateway? connectionGateway = null,
        LocalizationService? localization = null,
        IUserPreferencesStore? preferencesStore = null,
        IStorageUsageService? storageService = null)
    {
        IServerConnectionGateway gateway = connectionGateway ?? new ShowcaseServerConnectionGateway();
        LocalizationService loc = localization ?? new();
        AppShellViewModel shell = new(dispatcher, gateway, loc, time, preferencesStore, storageService);

        if (startInWorkspace)
        {
            IWorkspaceSession showcase = new ShowcaseWorkspaceSession(time);
            _ = shell.AttachSessionAsync(showcase);
        }

        return shell;
    }

    /// <summary>Attaches an isolated <see cref="IWorkspaceSession"/> scope and activates it.</summary>
    public async Task AttachSessionAsync(IWorkspaceSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        string scopeKey = session.Account.ScopeKey;
        if (_scopes.TryGetValue(scopeKey, out WorkspaceViewModel? existing))
        {
            await existing.DisposeAsync().ConfigureAwait(true);
        }

        WorkspaceViewModel workspace = new(
            session,
            _dispatcher,
            _loc,
            _time,
            this.RefreshRailBadges);
        workspace.ApplyPreferences(this.Settings.ToPreferences());

        _scopes[scopeKey] = workspace;
        await workspace.InitializeAsync().ConfigureAwait(true);

        this.RebuildServerRail(scopeKey);
        this.ActiveWorkspace = workspace;
        this.UpdateSettingsAccountSummary(workspace);
        this.IsShowingChooseServer = false;
        this.ChooseServer.CanCancel = _scopes.Count > 0;
        this.RefreshRailBadges();
    }

    /// <summary>Opens the Settings modal at the specified <paramref name="section"/>.</summary>
    [RelayCommand]
    private void OpenSettingsSection(SettingsSection section) => this.Settings.OpenAt(section);

    /// <summary>Exits the desktop application when supported.</summary>
    [RelayCommand]
    private void QuitApplication() => this.QuitRequested?.Invoke();

    /// <summary>Cycles between Dark, Light, and System themes.</summary>
    [RelayCommand]
    private void CycleTheme()
        => this.ThemePreference = this.ThemePreference switch
        {
            ThemePreference.System => ThemePreference.Dark,
            ThemePreference.Dark => ThemePreference.Light,
            ThemePreference.Light => ThemePreference.Dark,
            _ => ThemePreference.Dark,
        };

    partial void OnThemePreferenceChanged(ThemePreference value) => this.Settings.SyncThemeFromShell(value);

    /// <summary>Toggles between Vietnamese and English localization live.</summary>
    [RelayCommand]
    private void ToggleLocale() => _loc.ToggleLocale();

    /// <summary>Opens the Choose-Server screen to add another organization/server scope.</summary>
    [RelayCommand]
    private void ShowAddServer()
    {
        this.ChooseServer.CanCancel = _scopes.Count > 0;
        this.IsShowingChooseServer = true;
    }

    /// <summary>Signs out and wipes only the active server scope.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task SignOutActiveScopeAsync()
    {
        if (this.ActiveWorkspace is null)
        {
            return;
        }

        string scopeKey = this.ActiveWorkspace.Account.ScopeKey;
        _ = _scopes.Remove(scopeKey);
        await this.ActiveWorkspace.DisposeAsync().ConfigureAwait(true);

        this.ActiveWorkspace = null;
        if (_scopes.Count > 0)
        {
            using Dictionary<string, WorkspaceViewModel>.Enumerator enumerator = _scopes.GetEnumerator();
            if (enumerator.MoveNext())
            {
                this.ActivateScope(enumerator.Current.Key);
            }
        }
        else
        {
            this.Servers.Clear();
            this.ChooseServer.CanCancel = false;
            this.IsShowingChooseServer = true;
        }

        this.RefreshRailBadges();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (WorkspaceViewModel workspace in _scopes.Values)
        {
            await workspace.DisposeAsync().ConfigureAwait(true);
        }

        _scopes.Clear();
    }

    private void ActivateScope(string scopeKey)
    {
        if (!_scopes.TryGetValue(scopeKey, out WorkspaceViewModel? target))
        {
            return;
        }

        this.ActiveWorkspace = target;
        this.UpdateSettingsAccountSummary(target);
        this.IsShowingChooseServer = false;

        for (int i = 0; i < this.Servers.Count; i++)
        {
            this.Servers[i].IsSelected = string.Equals(this.Servers[i].ScopeKey, scopeKey, StringComparison.Ordinal);
        }
    }

    private void OnPreferencesChanged(UserPreferences prefs)
    {
        if (this.ThemePreference != prefs.Theme)
        {
            this.ThemePreference = prefs.Theme;
        }

        foreach (WorkspaceViewModel workspace in _scopes.Values)
        {
            workspace.ApplyPreferences(prefs);
        }
    }

    private void UpdateSettingsAccountSummary(WorkspaceViewModel workspace)
    {
        ServerAccountDescriptor account = workspace.Account;
        this.Settings.UpdateActiveAccount(
            account.DisplayName,
            account.OrganizationName,
            VietnameseTextFolder.ExtractInitials(account.DisplayName),
            account.Server.DisplayHost);
    }

    private async Task SyncActiveWorkspaceAsync()
    {
        if (this.ActiveWorkspace is not null)
        {
            await this.ActiveWorkspace.InitializeAsync().ConfigureAwait(true);
        }
    }

    private void CancelAddServer()
    {
        if (_scopes.Count > 0 && this.ActiveWorkspace is not null)
        {
            this.IsShowingChooseServer = false;
        }
    }

    private async void OpenShowcaseAsync()
        => await this.AttachSessionAsync(new ShowcaseWorkspaceSession(_time)).ConfigureAwait(true);

    private void RebuildServerRail(string activeScopeKey)
    {
        List<ServerRailItemViewModel> items = new(_scopes.Count);
        foreach (KeyValuePair<string, WorkspaceViewModel> kvp in _scopes)
        {
            ServerAccountDescriptor account = kvp.Value.Account;
            string initials = VietnameseTextFolder.ExtractInitials(account.OrganizationName);
            items.Add(new ServerRailItemViewModel(
                account.ScopeKey,
                initials,
                account.Server.DisplayHost,
                account.OrganizationName,
                account.IsShowcase,
                this.ActivateScope)
            {
                IsSelected = string.Equals(kvp.Key, activeScopeKey, StringComparison.Ordinal),
                BadgeCount = kvp.Value.ScopePriorityBadgeCount,
                HasPlainUnreadDot = kvp.Value.ScopeHasPlainUnread,
            });
        }

        this.Servers.ReplaceAll(items);
    }

    private void RefreshRailBadges()
    {
        int globalCount = 0;
        for (int i = 0; i < this.Servers.Count; i++)
        {
            ServerRailItemViewModel item = this.Servers[i];
            if (_scopes.TryGetValue(item.ScopeKey, out WorkspaceViewModel? workspace))
            {
                item.BadgeCount = workspace.ScopePriorityBadgeCount;
                item.HasPlainUnreadDot = workspace.ScopeHasPlainUnread;
                globalCount += workspace.ScopePriorityBadgeCount;
            }
        }

        this.GlobalBadgeCount = globalCount;
    }
}
