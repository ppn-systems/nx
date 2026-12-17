// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Preferences;
using Nx.UI.Core.Services;
using Nx.UI.Core.Storage;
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
    private readonly INotificationService _notificationService;
    private readonly IdleLockMonitor _idleLockMonitor;
    private readonly bool _hasExplicitScreenCapture;
    private readonly bool _hasExplicitClipboard;
    private readonly Dictionary<string, WorkspaceViewModel> _scopes = new(StringComparer.Ordinal);
    private IScreenCaptureService _screenCaptureService;
    private IClipboardService _clipboardService;
    private string _toastTargetScopeKey = string.Empty;
    private Guid _toastTargetRoomId;
    private bool _disposed;

    /// <summary>Initializes a new <see cref="AppShellViewModel"/>.</summary>
    public AppShellViewModel(
        IUIDispatcher dispatcher,
        IServerConnectionGateway connectionGateway,
        LocalizationService localization,
        TimeProvider? time = null,
        IUserPreferencesStore? preferencesStore = null,
        IStorageUsageService? storageService = null,
        IStartupRegistrationService? startupService = null,
        INotificationService? notificationService = null,
        IScreenCaptureService? screenCaptureService = null,
        IClipboardService? clipboardService = null,
        TimeSpan? idleLockTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(connectionGateway);
        ArgumentNullException.ThrowIfNull(localization);

        _dispatcher = dispatcher;
        _loc = localization;
        _time = time ?? TimeProvider.System;
        _notificationService = notificationService ?? new InMemoryNotificationService();
        _hasExplicitScreenCapture = screenCaptureService is not null;
        _hasExplicitClipboard = clipboardService is not null;
        _screenCaptureService = screenCaptureService ?? new InMemoryScreenCaptureService();
        _clipboardService = clipboardService ?? new InMemoryClipboardService();
        _idleLockMonitor = new IdleLockMonitor(_time, idleLockTimeout);

        _loc.LocaleChanged += this.OnLocaleChanged;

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
            this.SyncActiveWorkspaceAsync,
            startupService,
            this.LockWorkspaceNow,
            this.SendTestNotification);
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
    [NotifyPropertyChangedFor(nameof(ActiveAccountInitials))]
    [NotifyPropertyChangedFor(nameof(ActiveOrganizationName))]
    public partial WorkspaceViewModel? ActiveWorkspace { get; set; }

    /// <summary>True when showing the Choose-Server onboarding screen.</summary>
    [ObservableProperty]
    public partial bool IsShowingChooseServer { get; set; } = true;

    /// <summary>True when the workspace is locked manually or due to idle timeout.</summary>
    [ObservableProperty]
    public partial bool IsWorkspaceLocked { get; set; }

    /// <summary>True when the in-app notification toast banner is visible.</summary>
    [ObservableProperty]
    public partial bool IsNotificationToastVisible { get; set; }

    /// <summary>Title displayed in the active in-app toast banner.</summary>
    [ObservableProperty]
    public partial string NotificationToastTitle { get; set; } = string.Empty;

    /// <summary>Subtitle displayed in the active in-app toast banner.</summary>
    [ObservableProperty]
    public partial string NotificationToastSubtitle { get; set; } = string.Empty;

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

    /// <summary>Initials of the signed-in user in the active workspace.</summary>
    public string ActiveAccountInitials => VietnameseTextFolder.ExtractInitials(this.ActiveAccountDisplayName);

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
        IStorageUsageService? storageService = null,
        IStartupRegistrationService? startupService = null,
        INotificationService? notificationService = null,
        IScreenCaptureService? screenCaptureService = null,
        IClipboardService? clipboardService = null,
        TimeSpan? idleLockTimeout = null)
    {
        IServerConnectionGateway gateway = connectionGateway ?? new ShowcaseServerConnectionGateway();
        LocalizationService loc = localization ?? new();
        AppShellViewModel shell = new(
            dispatcher,
            gateway,
            loc,
            time,
            preferencesStore,
            storageService,
            startupService,
            notificationService,
            screenCaptureService,
            clipboardService,
            idleLockTimeout);

        if (startInWorkspace)
        {
            IWorkspaceSession showcase = new ShowcaseWorkspaceSession(time);
            _ = shell.AttachSessionAsync(showcase);
        }

        return shell;
    }

    /// <summary>Attaches platform view services when explicit services were not injected.</summary>
    public void AttachFallbackViewServices(IScreenCaptureService screenCapture, IClipboardService clipboard)
    {
        ArgumentNullException.ThrowIfNull(screenCapture);
        ArgumentNullException.ThrowIfNull(clipboard);

        if (!_hasExplicitScreenCapture)
        {
            _screenCaptureService = screenCapture;
        }

        if (!_hasExplicitClipboard)
        {
            _clipboardService = clipboard;
            foreach (WorkspaceViewModel workspace in _scopes.Values)
            {
                workspace.SetClipboardTextProvider(() => _clipboardService.GetTextAsync());
            }
        }
    }

    /// <summary>Records user input activity to reset the idle-lock timer.</summary>
    public void RecordUserActivity()
    {
        if (!this.IsWorkspaceLocked)
        {
            _idleLockMonitor.RecordActivity();
        }
    }

    /// <summary>Locks the workspace when <see cref="SettingsViewModel.LockOnIdle"/> is active and the idle timeout elapsed.</summary>
    public bool EvaluateIdleLock()
    {
        bool shouldLock = _idleLockMonitor.ShouldLock(
            this.Settings.LockOnIdle,
            this.IsWorkspaceLocked,
            !this.IsShowingChooseServer && this.ActiveWorkspace is not null);
        if (!shouldLock)
        {
            return false;
        }

        this.Settings.IsOpen = false;
        this.IsWorkspaceLocked = true;
        return true;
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
            this.RefreshRailBadges,
            () => _clipboardService.GetTextAsync(),
            (roomId, roomTitle, senderName) => this.OnWorkspaceIncomingMessage(scopeKey, roomId, roomTitle, senderName));
        workspace.ApplyPreferences(this.Settings.ToPreferences());

        _scopes[scopeKey] = workspace;
        await workspace.InitializeAsync().ConfigureAwait(true);

        this.RebuildServerRail(scopeKey);
        this.ActiveWorkspace = workspace;
        this.UpdateSettingsAccountSummary(workspace);
        this.IsShowingChooseServer = false;
        this.IsWorkspaceLocked = false;
        _idleLockMonitor.RecordActivity();
        this.ChooseServer.CanCancel = _scopes.Count > 0;

        string slug = string.IsNullOrWhiteSpace(session.Account.OrganizationSlug)
            ? session.Account.OrganizationName
            : session.Account.OrganizationSlug;
        this.Settings.RecordLastSignIn(session.Account.Server.DisplayHost, slug, session.Account.Email);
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
        this.IsWorkspaceLocked = false;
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
            UserPreferences prefs = this.Settings.ToPreferences();
            if (prefs.RememberLastSignIn)
            {
                this.ChooseServer.ApplyRememberedAccount(prefs.LastServerHost, prefs.LastOrganizationSlug, prefs.LastEmail);
            }
            else
            {
                this.ChooseServer.ClearRememberedAccount();
            }

            this.IsShowingChooseServer = true;
        }

        this.RefreshRailBadges();
    }

    /// <summary>Locks the active workspace immediately.</summary>
    [RelayCommand]
    public void LockWorkspaceNow()
    {
        if (this.ActiveWorkspace is null || this.IsShowingChooseServer)
        {
            return;
        }

        this.Settings.IsOpen = false;
        this.IsWorkspaceLocked = true;
    }

    /// <summary>Unlocks the workspace and resets the idle timer.</summary>
    [RelayCommand]
    public void UnlockWorkspace()
    {
        this.IsWorkspaceLocked = false;
        _idleLockMonitor.RecordActivity();
    }

    /// <summary>Captures a screenshot with or without the Nx window chrome and attaches it to the composer.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    public async Task CaptureScreenAsync(bool includeAppWindow)
    {
        if (this.IsWorkspaceLocked || this.IsShowingChooseServer)
        {
            return;
        }

        ScreenCaptureOutcome outcome = await _screenCaptureService.CaptureAsync(includeAppWindow).ConfigureAwait(true);
        if (!outcome.Succeeded)
        {
            return;
        }

        string fileName = Path.GetFileName(outcome.SavedFilePath);
        ChatAttachmentPreview preview = new()
        {
            FileName = fileName,
            FileSizeLabel = StorageSizeFormatter.FormatBytes(outcome.ByteLength),
            PreviewTitle = _loc.Get("CapturedImagePreviewTitle"),
            PreviewSummary = includeAppWindow
                ? _loc.Get("CapturedImageWithWindowSummary")
                : _loc.Get("CapturedImageCleanSummary"),
            IsImage = true,
        };

        this.ActiveWorkspace?.AttachCapturedScreenshot(preview);
        _toastTargetScopeKey = this.ActiveWorkspace?.Account.ScopeKey ?? string.Empty;
        _toastTargetRoomId = this.ActiveWorkspace?.ActiveRoomId ?? Guid.Empty;
        this.NotificationToastTitle = _loc.Get("ToastCaptureSavedTitle");
        this.NotificationToastSubtitle = _loc.Format("ToastCaptureSavedSubtitleFormat", fileName);
        this.IsNotificationToastVisible = true;
    }

    /// <summary>Opens the conversation referenced by the active notification toast.</summary>
    [RelayCommand]
    private async Task OpenNotificationToastAsync()
    {
        this.IsNotificationToastVisible = false;
        this.Settings.IsOpen = false;

        if (!string.IsNullOrEmpty(_toastTargetScopeKey) && _scopes.ContainsKey(_toastTargetScopeKey))
        {
            this.ActivateScope(_toastTargetScopeKey);
        }

        if (_toastTargetRoomId != Guid.Empty && this.ActiveWorkspace is not null)
        {
            await this.ActiveWorkspace.SelectRoomAsync(_toastTargetRoomId).ConfigureAwait(true);
        }
    }

    /// <summary>Dismisses the active in-app notification toast.</summary>
    [RelayCommand]
    private void DismissNotificationToast() => this.IsNotificationToastVisible = false;

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _loc.LocaleChanged -= this.OnLocaleChanged;
        this.Settings.PreferencesChanged -= this.OnPreferencesChanged;
        this.Settings.Detach();
        this.ChooseServer.Detach();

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

        if (!prefs.EnableNotifications)
        {
            this.IsNotificationToastVisible = false;
        }

        if (prefs.RememberLastSignIn)
        {
            if (!string.IsNullOrWhiteSpace(prefs.LastServerHost)
                && string.IsNullOrWhiteSpace(this.ChooseServer.ServerUrlInput))
            {
                this.ChooseServer.ApplyRememberedAccount(prefs.LastServerHost, prefs.LastOrganizationSlug, prefs.LastEmail);
            }
        }
        else
        {
            this.ChooseServer.ClearRememberedAccount();
        }

        foreach (WorkspaceViewModel workspace in _scopes.Values)
        {
            workspace.ApplyPreferences(prefs);
        }
    }

    private void OnWorkspaceIncomingMessage(string scopeKey, Guid roomId, string roomTitle, string senderName)
    {
        if (!this.Settings.EnableNotifications || this.IsWorkspaceLocked)
        {
            return;
        }

        bool viewingActiveRoomBottom = !this.Settings.IsOpen
            && !this.IsShowingChooseServer
            && this.ActiveWorkspace is not null
            && string.Equals(this.ActiveWorkspace.Account.ScopeKey, scopeKey, StringComparison.Ordinal)
            && this.ActiveWorkspace.ActiveRoomId == roomId
            && this.ActiveWorkspace.IsAtBottom;

        if (viewingActiveRoomBottom)
        {
            return;
        }

        _toastTargetScopeKey = scopeKey;
        _toastTargetRoomId = roomId;
        this.NotificationToastTitle = _loc.Format("ToastNewMessageTitleFormat", senderName);
        this.NotificationToastSubtitle = _loc.Format("ToastNewMessageSubtitleFormat", roomTitle);
        this.IsNotificationToastVisible = true;

        if (this.Settings.EnableNotificationSound)
        {
            _notificationService.PlayNotificationSound();
        }
    }

    private void SendTestNotification()
    {
        if (!this.Settings.EnableNotifications)
        {
            return;
        }

        string roomTitle = this.ActiveWorkspace?.ActiveRoomTitle ?? this.ActiveOrganizationName;
        if (string.IsNullOrWhiteSpace(roomTitle))
        {
            roomTitle = "PPN Systems";
        }

        _toastTargetScopeKey = this.ActiveWorkspace?.Account.ScopeKey ?? string.Empty;
        _toastTargetRoomId = this.ActiveWorkspace?.ActiveRoomId ?? Guid.Empty;
        this.NotificationToastTitle = _loc.Format("ToastNewMessageTitleFormat", _loc.Get("ToastTestSenderName"));
        this.NotificationToastSubtitle = _loc.Format("ToastNewMessageSubtitleFormat", roomTitle);
        this.IsNotificationToastVisible = true;

        if (this.Settings.EnableNotificationSound)
        {
            _notificationService.PlayNotificationSound();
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
            await this.ActiveWorkspace.SyncWorkspaceAsync().ConfigureAwait(true);
        }
    }

    private void CancelAddServer()
    {
        if (_scopes.Count > 0 && this.ActiveWorkspace is not null)
        {
            this.IsShowingChooseServer = false;
        }
    }

    private Task OpenShowcaseAsync()
        => this.AttachSessionAsync(new ShowcaseWorkspaceSession(_time));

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

    private void OnLocaleChanged()
    {
        this.OnPropertyChanged(nameof(this.LocaleLabel));
        this.OnPropertyChanged(nameof(this.LocaleDisplayName));
        this.OnPropertyChanged(nameof(this.ThemeLabel));
    }
}
