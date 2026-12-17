// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Services;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Onboarding;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.ViewModels.Shell;

/// <summary>
/// Top-level application ViewModel managing isolated <see cref="WorkspaceViewModel"/> scopes,
/// the Choose-Server onboarding screen, global unread badges, theme preference, and localization.
/// </summary>
public sealed partial class AppShellViewModel : ObservableObject, IAsyncDisposable
{
    private readonly IUiDispatcher _dispatcher;
    private readonly NxLocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly Dictionary<string, WorkspaceViewModel> _scopes = new(StringComparer.Ordinal);
    private HttpClient? _ownedHttpClient;
    private bool _disposed;

    /// <summary>Initializes a new <see cref="AppShellViewModel"/>.</summary>
    public AppShellViewModel(
        IUiDispatcher dispatcher,
        IServerDiscoveryGateway discoveryGateway,
        NxLocalizationService localization,
        TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(discoveryGateway);
        ArgumentNullException.ThrowIfNull(localization);

        _dispatcher = dispatcher;
        _loc = localization;
        _time = time ?? TimeProvider.System;

        _loc.LocaleChanged += () => this.OnPropertyChanged(nameof(this.LocaleLabel));

        this.ChooseServer = new ChooseServerViewModel(
            discoveryGateway,
            _loc,
            this.HandleOidcSignInRequestedAsync,
            this.OpenShowcaseAsync,
            this.CancelAddServer);
    }

    /// <summary>Servers/accounts pinned on the navigation rail.</summary>
    public ObservableRangeList<ServerRailItemViewModel> Servers { get; } = [];

    /// <summary>Choose-Server &amp; OIDC sign-in ViewModel.</summary>
    public ChooseServerViewModel ChooseServer { get; }

    /// <summary>Active workspace scope, or <see langword="null"/> when onboarding.</summary>
    [ObservableProperty]
    public partial WorkspaceViewModel? ActiveWorkspace { get; set; }

    /// <summary>True when showing the Choose-Server onboarding screen.</summary>
    [ObservableProperty]
    public partial bool IsShowingChooseServer { get; set; } = true;

    /// <summary>Selected Light/Dark/System theme preference.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ThemeLabel))]
    public partial NxThemePreference ThemePreference { get; set; } = NxThemePreference.Dark;

    /// <summary>Sum of priority unread badges across all active server scopes.</summary>
    [ObservableProperty]
    public partial int GlobalBadgeCount { get; set; }

    /// <summary>Short label for the theme toggle button.</summary>
    public string ThemeLabel => this.ThemePreference switch
    {
        NxThemePreference.System => _loc.Pick("Hệ thống", "System"),
        NxThemePreference.Dark => _loc.Pick("Tối", "Dark"),
        NxThemePreference.Light => _loc.Pick("Sáng", "Light"),
        _ => _loc.Pick("Hệ thống", "System"),
    };

    /// <summary>Short label for the language toggle button.</summary>
    public string LocaleLabel => _loc.Locale == NxLocale.Vietnamese ? "VI" : "EN";

    /// <summary>Creates a ready-to-use shell with an optional pre-loaded Showcase workspace.</summary>
    public static AppShellViewModel CreateShowcaseShell(
        IUiDispatcher dispatcher,
        TimeProvider? time = null,
        bool startInWorkspace = true)
    {
        HttpClient httpClient = new();
        HttpServerDiscoveryGateway gateway = new(httpClient, time);
        NxLocalizationService loc = new();
        AppShellViewModel shell = new(dispatcher, gateway, loc, time)
        {
            _ownedHttpClient = httpClient,
        };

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

        _scopes[scopeKey] = workspace;
        await workspace.InitializeAsync().ConfigureAwait(true);

        this.RebuildServerRail(scopeKey);
        this.ActiveWorkspace = workspace;
        this.IsShowingChooseServer = false;
        this.ChooseServer.CanCancel = _scopes.Count > 0;
        this.RefreshRailBadges();
    }

    /// <summary>Cycles between Dark, Light, and System themes.</summary>
    [RelayCommand]
    private void CycleTheme()
        => this.ThemePreference = this.ThemePreference switch
        {
            NxThemePreference.System => NxThemePreference.Dark,
            NxThemePreference.Dark => NxThemePreference.Light,
            NxThemePreference.Light => NxThemePreference.Dark,
            _ => NxThemePreference.Dark,
        };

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
        _ownedHttpClient?.Dispose();
        _ownedHttpClient = null;
    }

    private void ActivateScope(string scopeKey)
    {
        if (!_scopes.TryGetValue(scopeKey, out WorkspaceViewModel? target))
        {
            return;
        }

        this.ActiveWorkspace = target;
        this.IsShowingChooseServer = false;

        for (int i = 0; i < this.Servers.Count; i++)
        {
            this.Servers[i].IsSelected = string.Equals(this.Servers[i].ScopeKey, scopeKey, StringComparison.Ordinal);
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

    private Task HandleOidcSignInRequestedAsync(VerifiedServerProfile profile, string provider)
    {
        _ = profile;
        _ = provider;
        this.ChooseServer.HasError = true;
        this.ChooseServer.ErrorTitle = _loc.Pick("Chờ luồng OIDC trình duyệt hệ thống", "System browser OIDC pending");
        this.ChooseServer.ErrorMessage = _loc.Pick(
            "Máy chủ đã được xác minh và ghim khóa X25519 thành công. Nhấn \"Trải nghiệm Giao diện Mẫu (Showcase)\" để xem toàn bộ giao diện chat ngay lập tức.",
            "Server verified and X25519 key pinned. Use Interactive Showcase to explore the workspace immediately.");
        return Task.CompletedTask;
    }

    private void RebuildServerRail(string selectedScopeKey)
    {
        List<ServerRailItemViewModel> items = new(_scopes.Count);
        foreach (KeyValuePair<string, WorkspaceViewModel> kv in _scopes)
        {
            ServerAccountDescriptor acc = kv.Value.Account;
            items.Add(new ServerRailItemViewModel(
                acc.ScopeKey,
                VietnameseTextFolder.ExtractInitials(acc.OrganizationName),
                acc.Server.DisplayName,
                acc.OrganizationName,
                acc.IsShowcase,
                this.ActivateScope)
            {
                IsSelected = string.Equals(acc.ScopeKey, selectedScopeKey, StringComparison.Ordinal),
                BadgeCount = kv.Value.ScopePriorityBadgeCount,
                HasPlainUnreadDot = kv.Value.ScopeHasPlainUnread,
            });
        }

        this.Servers.ReplaceAll(items);
    }

    private void RefreshRailBadges()
    {
        int total = 0;
        for (int i = 0; i < this.Servers.Count; i++)
        {
            ServerRailItemViewModel rail = this.Servers[i];
            if (_scopes.TryGetValue(rail.ScopeKey, out WorkspaceViewModel? vm))
            {
                rail.BadgeCount = vm.ScopePriorityBadgeCount;
                rail.HasPlainUnreadDot = vm.ScopeHasPlainUnread;
                total += vm.ScopePriorityBadgeCount;
            }
        }

        this.GlobalBadgeCount = total;
    }
}
