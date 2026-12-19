// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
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
    private readonly Func<IWorkspaceSession>? _showcaseSessionFactory;
    private readonly IFilePickerService _filePickerService;
    private readonly IVideoPlaybackFactory? _videoPlayback;
    private readonly IScreenCaptureService _screenCaptureService;
    private readonly IClipboardService _clipboardService;
    private readonly IServerConnectionGateway _gateway;
    private readonly Dictionary<string, WorkspaceViewModel> _scopes = new(StringComparer.Ordinal);
    private string _toastTargetScopeKey = string.Empty;
    private Guid _toastTargetRoomId;
    private readonly IPrivacyNoticeClientSource? _privacyClients;
    private IWorkspaceSession? _pendingGateSession;
    private bool _disposed;

    /// <summary>Initializes a new <see cref="AppShellViewModel"/>.</summary>
    public AppShellViewModel(
        IUIDispatcher dispatcher,
        IServerConnectionGateway connectionGateway,
        LocalizationService localization,
        IUserPreferencesStore preferencesStore,
        IStorageUsageService storageService,
        IStartupRegistrationService startupService,
        INotificationService notificationService,
        IScreenCaptureService screenCaptureService,
        IClipboardService clipboardService,
        IFilePickerService filePickerService,
        TimeProvider? time = null,
        TimeSpan? idleLockTimeout = null,
        Func<IWorkspaceSession>? showcaseSessionFactory = null,
        IVideoPlaybackFactory? videoPlayback = null,
        IPrivacyAckStore? privacyAckStore = null,
        IPrivacyNoticeClientSource? privacyNoticeClients = null,
        int privacyNoticeVersion = PrivacyNoticeContent.CurrentVersion)
    {
        _videoPlayback = videoPlayback;
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(connectionGateway);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(preferencesStore);
        ArgumentNullException.ThrowIfNull(storageService);
        ArgumentNullException.ThrowIfNull(startupService);
        ArgumentNullException.ThrowIfNull(notificationService);
        ArgumentNullException.ThrowIfNull(screenCaptureService);
        ArgumentNullException.ThrowIfNull(clipboardService);
        ArgumentNullException.ThrowIfNull(filePickerService);

        _dispatcher = dispatcher;
        _gateway = connectionGateway;
        _loc = localization;
        _time = time ?? TimeProvider.System;
        _notificationService = notificationService;
        _filePickerService = filePickerService;
        _screenCaptureService = screenCaptureService;
        _clipboardService = clipboardService;
        _showcaseSessionFactory = showcaseSessionFactory;
        _idleLockMonitor = new IdleLockMonitor(_time, idleLockTimeout);

        _loc.LocaleChanged += this.OnLocaleChanged;

        _privacyClients = privacyNoticeClients;

        // Without a store and a client source the gate is disabled: it always lets the workspace through.
        this.PrivacyNotice = new PrivacyNoticeGateViewModel(
            _loc,
            privacyAckStore ?? NullPrivacyAckStore.Instance,
            privacyNoticeClients ?? NullPrivacyNoticeClientSource.Instance,
            _time,
            privacyNoticeVersion);
        this.PrivacyNotice.Cleared += this.OnPrivacyNoticeCleared;
        this.PrivacyNotice.SignOutRequested = () => _ = this.SignOutFromPrivacyGateAsync();

        this.ChooseServer = new ChooseServerViewModel(
            connectionGateway,
            _loc,
            this.OnSignedInAsync,
            showcaseSessionFactory is null ? null : this.OpenShowcaseAsync,
            this.CancelAddServer);

        this.Settings = new SettingsViewModel(
            _loc,
            preferencesStore,
            storageService,
            _time,
            () => Math.Max(0, _scopes.Count - 1),
            this.SyncActiveWorkspaceAsync,
            startupService,
            this.LockWorkspaceNow,
            this.SendTestNotification,
            this.ChangeActiveAccountPasswordAsync,
            this.ShowAddServer,
            () => this.SignOutActiveScopeCommand.ExecuteAsync(null));
        this.Settings.PreferencesChanged += this.OnPreferencesChanged;

        this.Profile = new ProfileModalViewModel(
            _loc,
            _filePickerService,
            () => this.ActiveWorkspace?.Session,
            () => this.ActiveWorkspace?.Account,
            this.OnOwnProfileUpdated,
            this.StartDirectChatFromProfileAsync,
            id => this.ActiveWorkspace?.Contacts.GetRelationship(id).Kind ?? ContactRelationshipKind.Friend,
            async id =>
            {
                if (this.ActiveWorkspace is { } ws)
                {
                    string greeting = _loc.Format("ContactsDefaultGreetingFormat", ws.Account.DisplayName);
                    if (await ws.Session.SendFriendRequestAsync(id, greeting, "profile").ConfigureAwait(true) is (OpStatus.Ok, _, _))
                    {
                        await ws.Contacts.RefreshAsync().ConfigureAwait(true);
                    }
                }
            });
    }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>Servers/accounts pinned on the navigation rail.</summary>
    public ObservableRangeList<ServerRailItemViewModel> Servers { get; } = [];

    /// <summary>Choose-Server, SSH TOFU, and Sign-In ViewModel.</summary>
    public ChooseServerViewModel ChooseServer { get; }

    /// <summary>Blocking privacy notice acknowledgement gate shown before a workspace is attached.</summary>
    public PrivacyNoticeGateViewModel PrivacyNotice { get; }

    /// <summary>Multi-category Settings modal ViewModel.</summary>
    public SettingsViewModel Settings { get; }

    /// <summary>User and colleague profile modal ViewModel.</summary>
    public ProfileModalViewModel Profile { get; }

    /// <summary>Downloaded avatar image bytes for the active signed-in user, or <see langword="null"/> to fall back to initials.</summary>
    [ObservableProperty]
    public partial byte[]? ActiveAccountAvatarBytes { get; set; }

    /// <summary>Active workspace scope, or <see langword="null"/> when onboarding.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveAccountDisplayName))]
    [NotifyPropertyChangedFor(nameof(ActiveAccountInitials))]
    [NotifyPropertyChangedFor(nameof(ActiveAccountColorIndex))]
    [NotifyPropertyChangedFor(nameof(ActiveOrganizationName))]
    [NotifyPropertyChangedFor(nameof(ShowSelfOnlineStatus))]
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
    public partial ThemePreference ThemePreference { get; set; } = ThemePreference.Dark;

    /// <summary>True when running in a desktop lifetime that supports quitting.</summary>
    [ObservableProperty]
    public partial bool CanQuit { get; set; }

    /// <summary>True when running on a narrow mobile or compact viewport.</summary>
    [ObservableProperty]
    public partial bool IsCompactLayout { get; set; }

    /// <summary>Optional desktop shutdown callback invoked by <see cref="QuitApplicationCommand"/>.</summary>
    public Action? QuitRequested { get; set; }

    /// <summary>Full localized name of the active language.</summary>
    public string LocaleDisplayName => _loc.Get("CurrentLanguageDisplayName");

    /// <summary>Display name of the signed-in user in the active workspace.</summary>
    public string ActiveAccountDisplayName => this.ActiveWorkspace?.Account.DisplayName ?? string.Empty;

    /// <summary>Initials of the signed-in user in the active workspace.</summary>
    public string ActiveAccountInitials => VietnameseTextFolder.ExtractInitials(this.ActiveAccountDisplayName);

    /// <summary>Organization name of the active workspace.</summary>
    public string ActiveOrganizationName => this.ActiveWorkspace?.Account.OrganizationName ?? string.Empty;

    /// <summary>Deterministic avatar color index (<c>0..5</c>) for the active signed-in user.</summary>
    public int ActiveAccountColorIndex
        => this.ActiveWorkspace is null
            ? 0
            : AvatarPalette.FromId(this.ActiveWorkspace.Account.MemberId);

    /// <summary>Whether the signed-in user's online presence indicator is enabled in privacy settings.</summary>
    public bool ShowSelfOnlineStatus => this.Settings.ShowOnlineStatus;

    /// <summary>True when two or more server/organization scopes are active and the server switcher rail should be shown.</summary>
    public bool HasMultipleServers => this.Servers.Count > 1;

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
            _filePickerService,
            _time,
            this.RefreshRailBadges,
            () => _clipboardService.GetTextAsync(),
            (roomId, roomTitle, senderName) => this.OnWorkspaceIncomingMessage(scopeKey, roomId, roomTitle, senderName),
            memberId => this.Profile.OpenMemberProfileAsync(memberId),
            text => _clipboardService.SetTextAsync(text),
            () => _clipboardService.GetMediaFilesAsync(),
            includeWindow => this.CaptureScreenAsync(includeWindow),
            bytes => _clipboardService.SetImageAsync(bytes),
            _videoPlayback?.ForScope(scopeKey));
        workspace.ApplyPreferences(this.Settings.ToPreferences());
        workspace.SetCompactLayout(this.IsCompactLayout);

        _scopes[scopeKey] = workspace;
        if (session is ISessionConnectionWorkspaceSession connection)
        {
            connection.SessionEnded += () => _dispatcher.Post(() => this.OnSessionEnded(scopeKey, session));
            connection.ConnectionStateChanged += state =>
            {
                if (state == WorkspaceConnectionState.Connected)
                {
                    _dispatcher.Post(() => _ = this.RecheckPrivacyNoticeAsync(scopeKey));
                }
            };
            if (connection.ConnectionState == WorkspaceConnectionState.SignedOut)
            {
                // The server ended the session before this subscription existed.
                _dispatcher.Post(() => this.OnSessionEnded(scopeKey, session));
            }
        }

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
        _ = this.RefreshActiveAccountAvatarAsync(session);
    }

    /// <summary>
    /// Restores the last signed-in account without waiting for the network and shows its cached data;
    /// does nothing when a scope is already attached or the gateway cannot restore. Never throws.
    /// </summary>
    public async Task RestoreLastSessionAsync(CancellationToken ct = default)
    {
        if (_gateway is not ISessionRestoreGateway restore || _scopes.Count > 0)
        {
            return;
        }

        IWorkspaceSession? session = null;
        bool attached = false;
        try
        {
            // Vault and local-store I/O must not run on the UI thread: restore off-thread, attach back on the captured context.
            session = await Task.Run(() => restore.RestoreLastSessionAsync(ct), ct).ConfigureAwait(true);
            if (session is null)
            {
                return;
            }

            string restoredScope = session.Account.ScopeKey;
            if (!this.PrivacyNotice.HasClient(restoredScope)
                || await this.PrivacyNotice.IsLocallyAcknowledgedAsync(restoredScope, ct).ConfigureAwait(true))
            {
                await this.AttachSessionAsync(session).ConfigureAwait(true);
            }
            else
            {
                // Not covered locally: hold the session out of the workspace until the server confirms the acknowledgement.
                _pendingGateSession = session;
                _ = this.EvaluatePendingRestoreAsync(session);
            }

            attached = true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A failed restore falls back to the choose-server screen.
        }
        finally
        {
            if (!attached && session is not null && !_scopes.ContainsKey(session.Account.ScopeKey))
            {
                await session.DisposeAsync().ConfigureAwait(true);
                _privacyClients?.Release(session);
            }
        }
    }

    private async Task OnSignedInAsync(IWorkspaceSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (await this.PrivacyNotice.EvaluateAsync(session.Account.ScopeKey, mayBlockOnTransportFailure: true).ConfigureAwait(true))
        {
            await this.AttachSessionAsync(session).ConfigureAwait(true);
            return;
        }

        await this.DiscardPendingGateSessionAsync().ConfigureAwait(true);
        _pendingGateSession = session;
    }

    private async Task EvaluatePendingRestoreAsync(IWorkspaceSession session)
    {
        try
        {
            if (session is ISessionConnectionWorkspaceSession connection
                && connection.ConnectionState != WorkspaceConnectionState.Connected)
            {
                TaskCompletionSource connected = new(TaskCreationOptions.RunContinuationsAsynchronously);
                void OnState(WorkspaceConnectionState state)
                {
                    if (state is WorkspaceConnectionState.Connected or WorkspaceConnectionState.SignedOut)
                    {
                        _ = connected.TrySetResult();
                    }
                }

                connection.ConnectionStateChanged += OnState;
                try
                {
                    if (connection.ConnectionState == WorkspaceConnectionState.Connected)
                    {
                        _ = connected.TrySetResult();
                    }

                    this.PrivacyNotice.ShowChecking();
                    try
                    {
                        await connected.Task.WaitAsync(TimeSpan.FromSeconds(15), _time).ConfigureAwait(true);
                    }
                    catch (TimeoutException)
                    {
                        // Evaluate anyway: a failed check shows the retry screen.
                    }
                }
                finally
                {
                    connection.ConnectionStateChanged -= OnState;
                }
            }

            if (!ReferenceEquals(_pendingGateSession, session))
            {
                return;
            }

            if (await this.PrivacyNotice.EvaluateAsync(session.Account.ScopeKey, mayBlockOnTransportFailure: true).ConfigureAwait(true))
            {
                this.OnPrivacyNoticeCleared(session.Account.ScopeKey);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A failed evaluation leaves the gate in its last blocking state; the member can retry or sign out.
        }
    }

    private void OnPrivacyNoticeCleared(string scopeKey)
    {
        IWorkspaceSession? pending = _pendingGateSession;
        if (pending is null || !string.Equals(pending.Account.ScopeKey, scopeKey, StringComparison.Ordinal))
        {
            return;
        }

        _pendingGateSession = null;
        _ = this.AttachPendingAsync(pending);
    }

    private async Task AttachPendingAsync(IWorkspaceSession session)
    {
        try
        {
            await this.AttachSessionAsync(session).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await session.DisposeAsync().ConfigureAwait(true);
            _privacyClients?.Release(session);
        }
    }

    private async Task RecheckPrivacyNoticeAsync(string scopeKey)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _ = await this.PrivacyNotice.RecheckAsync(scopeKey).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A background re-check never surfaces an exception to the UI thread.
        }
    }

    private async Task SignOutFromPrivacyGateAsync()
    {
        try
        {
            if (_pendingGateSession is not null)
            {
                await this.DiscardPendingGateSessionAsync().ConfigureAwait(true);
                this.IsShowingChooseServer = true;
            }
            else if (this.ActiveWorkspace is not null)
            {
                await this.SignOutActiveScopeCommand.ExecuteAsync(null).ConfigureAwait(true);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Sign-out never surfaces an exception to the UI thread.
        }
        finally
        {
            this.PrivacyNotice.Reset();
        }
    }

    /// <summary>Signs out and disposes a session held back by the gate; deletes no local data, scope key or acknowledgement.</summary>
    private async Task DiscardPendingGateSessionAsync()
    {
        IWorkspaceSession? pending = _pendingGateSession;
        _pendingGateSession = null;
        if (pending is null)
        {
            return;
        }

        if (pending is ISessionConnectionWorkspaceSession connection)
        {
            await connection.SignOutAsync().ConfigureAwait(true);
        }

        await pending.DisposeAsync().ConfigureAwait(true);
        _privacyClients?.Release(pending);
    }

    private sealed class NullPrivacyAckStore : IPrivacyAckStore
    {
        public static NullPrivacyAckStore Instance { get; } = new();

        public Task<PrivacyAckRecord?> GetAsync(string scopeKey, CancellationToken ct = default) => Task.FromResult<PrivacyAckRecord?>(null);

        public Task SaveAsync(string scopeKey, PrivacyAckRecord record, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class NullPrivacyNoticeClientSource : IPrivacyNoticeClientSource
    {
        public static NullPrivacyNoticeClientSource Instance { get; } = new();

        public IPrivacyNoticeClient? Find(string scopeKey) => null;

        public void Release(IWorkspaceSession session)
        {
        }
    }

    private void OnSessionEnded(string scopeKey, IWorkspaceSession session)
    {
        if (_disposed
            || !_scopes.TryGetValue(scopeKey, out WorkspaceViewModel? workspace)
            || !ReferenceEquals(workspace.Session, session))
        {
            return;
        }

        _ = this.RemoveEndedScopeAsync(scopeKey);
    }

    private async Task RemoveEndedScopeAsync(string scopeKey)
    {
        try
        {
            await this.RemoveScopeAsync(scopeKey, endedByServer: true).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Removing an ended scope never surfaces an exception to the UI thread.
        }
    }

    /// <summary>Opens the Profile modal for the active signed-in user.</summary>
    [RelayCommand]
    private async Task OpenOwnProfileAsync()
    {
        if (this.ActiveWorkspace is null)
        {
            return;
        }

        await this.Profile.OpenOwnProfileAsync().ConfigureAwait(true);
    }

    /// <summary>Updates the responsive compact-layout flag across the shell, onboarding, settings, and all workspaces.</summary>
    public void SetCompactLayout(bool isCompact)
    {
        if (this.IsCompactLayout == isCompact)
        {
            return;
        }

        this.IsCompactLayout = isCompact;
        this.ChooseServer.IsCompactLayout = isCompact;
        this.Settings.IsCompactLayout = isCompact;
        foreach (WorkspaceViewModel workspace in _scopes.Values)
        {
            workspace.SetCompactLayout(isCompact);
        }
    }

    /// <summary>Opens the Settings modal at the specified <paramref name="section"/>.</summary>
    [RelayCommand]
    private void OpenSettingsSection(SettingsSection section) => this.Settings.OpenAt(section);

    /// <summary>Opens the mobile full-screen Settings category menu.</summary>
    [RelayCommand]
    private void OpenMobileSettingsMenu()
    {
        this.Settings.IsMobileSectionDetailOpen = false;
        this.Settings.IsOpen = true;
    }

    /// <summary>Navigates to the Messages conversation list so the user can search across chats on mobile.</summary>
    [RelayCommand]
    private async Task FocusMobileGlobalSearchAsync()
    {
        if (this.ActiveWorkspace is null)
        {
            return;
        }

        if (this.ActiveWorkspace.ActiveSection != WorkspaceSection.InternalChat)
        {
            await this.ActiveWorkspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.InternalChat).ConfigureAwait(true);
        }

        this.ActiveWorkspace.BackToConversationListCommand.Execute(null);
    }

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

    /// <summary>Signs out of the active server scope; only the session token is removed, never local data.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task SignOutActiveScopeAsync()
    {
        if (this.ActiveWorkspace is null)
        {
            return;
        }

        await this.RemoveScopeAsync(this.ActiveWorkspace.Account.ScopeKey, endedByServer: false).ConfigureAwait(true);
    }

    private async Task RemoveScopeAsync(string scopeKey, bool endedByServer)
    {
        if (!_scopes.TryGetValue(scopeKey, out WorkspaceViewModel? workspace))
        {
            return;
        }

        bool wasActive = ReferenceEquals(this.ActiveWorkspace, workspace);
        _ = _scopes.Remove(scopeKey);
        _videoPlayback?.ForScope(scopeKey).SweepTemporaryCopies();

        // Explicit sign-out only: stop pushes to this device and tell the server before the socket closes. A session ended
        // by the server, and app quit (which disposes workspaces elsewhere), send nothing.
        IWorkspaceSession session = workspace.Session;
        if (!endedByServer)
        {
            if (session is IPushRegistrationWorkspaceSession push)
            {
                await push.UnregisterPushAsync().ConfigureAwait(true);
            }

            if (session is ISessionConnectionWorkspaceSession connection)
            {
                await connection.SignOutAsync().ConfigureAwait(true);
            }
        }

        await workspace.DisposeAsync().ConfigureAwait(true);
        _privacyClients?.Release(session);

        if (!wasActive)
        {
            this.RebuildServerRail(this.ActiveWorkspace?.Account.ScopeKey ?? string.Empty);
            this.RefreshRailBadges();
            return;
        }

        this.ActiveWorkspace = null;
        this.IsWorkspaceLocked = false;
        if (_scopes.Count > 0)
        {
            using Dictionary<string, WorkspaceViewModel>.Enumerator enumerator = _scopes.GetEnumerator();
            if (enumerator.MoveNext())
            {
                string nextScopeKey = enumerator.Current.Key;
                this.RebuildServerRail(nextScopeKey);
                this.ActivateScope(nextScopeKey);
            }
        }
        else
        {
            this.Servers.Clear();
            this.OnPropertyChanged(nameof(this.HasMultipleServers));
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
            if (endedByServer)
            {
                this.ChooseServer.ShowSessionEndedNotice();
            }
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
        byte[]? bytes = File.Exists(outcome.SavedFilePath)
            ? await File.ReadAllBytesAsync(outcome.SavedFilePath).ConfigureAwait(true)
            : null;
        PickedMediaFile? picked = bytes is { Length: > 0 }
            ? new PickedMediaFile
            {
                FileName = fileName,
                ContentType = "image/png",
                Data = bytes,
            }
            : null;
        ChatAttachmentPreview preview = new()
        {
            FileName = fileName,
            ContentType = "image/png",
            SizeBytes = outcome.ByteLength,
            FileSizeLabel = StorageSizeFormatter.FormatBytes(outcome.ByteLength),
            PreviewTitle = _loc.Get("CapturedImagePreviewTitle"),
            PreviewSummary = includeAppWindow
                ? _loc.Get("CapturedImageWithWindowSummary")
                : _loc.Get("CapturedImageCleanSummary"),
            IsImage = true,
            ImageBytes = bytes,
        };

        this.ActiveWorkspace?.AttachCapturedScreenshot(preview, picked);
        this.ShowInAppToast(
            this.ActiveWorkspace?.Account.ScopeKey ?? string.Empty,
            this.ActiveWorkspace?.ActiveRoomId ?? Guid.Empty,
            _loc.Get("ToastCaptureSavedTitle"),
            _loc.Format("ToastCaptureSavedSubtitleFormat", fileName),
            playSound: false);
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

    /// <summary>Tells the user that a picked file was rejected (for example, over the 50 MB limit) with an in-app toast.</summary>
    /// <param name="message">The localized reason.</param>
    public void NotifyFileRejected(string message)
        => this.ShowInAppToast(this.ActiveWorkspace?.Account.ScopeKey ?? string.Empty, Guid.Empty, _loc.Get("AttachmentRejectedTitle"), message, playSound: false);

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

        if (_pendingGateSession is { } held)
        {
            _pendingGateSession = null;
            await held.DisposeAsync().ConfigureAwait(true);
            _privacyClients?.Release(held);
        }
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
        _ = this.RefreshActiveAccountAvatarAsync(target.Session);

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

        this.OnPropertyChanged(nameof(this.ShowSelfOnlineStatus));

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

        if (this.ActiveWorkspace is { } active)
        {
            _ = active.SetAllowStrangerMessagesPreferenceAsync(prefs.AllowStrangerMessages);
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

        this.ShowInAppToast(
            scopeKey,
            roomId,
            _loc.Format("ToastNewMessageTitleFormat", senderName),
            _loc.Format("ToastNewMessageSubtitleFormat", roomTitle),
            playSound: this.Settings.EnableNotificationSound);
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

        this.ShowInAppToast(
            this.ActiveWorkspace?.Account.ScopeKey ?? string.Empty,
            this.ActiveWorkspace?.ActiveRoomId ?? Guid.Empty,
            _loc.Format("ToastNewMessageTitleFormat", _loc.Get("ToastTestSenderName")),
            _loc.Format("ToastNewMessageSubtitleFormat", roomTitle),
            playSound: this.Settings.EnableNotificationSound);
    }

    private void ShowInAppToast(
        string scopeKey,
        Guid roomId,
        string title,
        string subtitle,
        bool playSound)
    {
        _toastTargetScopeKey = scopeKey;
        _toastTargetRoomId = roomId;
        this.NotificationToastTitle = title;
        this.NotificationToastSubtitle = subtitle;
        this.IsNotificationToastVisible = true;

        if (playSound)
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
            account.Server.DisplayHost,
            this.ActiveAccountColorIndex);
    }

    private Task<OpStatus> ChangeActiveAccountPasswordAsync(
        string currentPassword,
        string newPassword,
        bool revokeOtherSessions)
        => this.ActiveWorkspace is null
            ? Task.FromResult(OpStatus.Unauthorized)
            : this.ActiveWorkspace.ChangeOwnPasswordAsync(currentPassword, newPassword, revokeOtherSessions);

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
        => _showcaseSessionFactory is null ? Task.CompletedTask : this.AttachSessionAsync(_showcaseSessionFactory());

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
                account.OrganizationName,
                this.ActivateScope)
            {
                IsSelected = string.Equals(kvp.Key, activeScopeKey, StringComparison.Ordinal),
                BadgeCount = kvp.Value.ScopePriorityBadgeCount,
            });
        }

        this.Servers.ReplaceAll(items);
        this.OnPropertyChanged(nameof(this.HasMultipleServers));
    }

    private void RefreshRailBadges()
    {
        for (int i = 0; i < this.Servers.Count; i++)
        {
            ServerRailItemViewModel item = this.Servers[i];
            if (_scopes.TryGetValue(item.ScopeKey, out WorkspaceViewModel? workspace))
            {
                item.BadgeCount = workspace.ScopePriorityBadgeCount;
            }
        }
    }

    private void OnLocaleChanged()
        => this.OnPropertyChanged(nameof(this.LocaleDisplayName));

    private void OnOwnProfileUpdated(MemberProfileModel profile)
    {
        this.ActiveAccountAvatarBytes = profile.AvatarBytes ?? this.Profile.AvatarBytes;
        this.OnPropertyChanged(nameof(this.ActiveAccountDisplayName));
        this.OnPropertyChanged(nameof(this.ActiveAccountInitials));
        this.OnPropertyChanged(nameof(this.ActiveAccountColorIndex));
        if (this.ActiveWorkspace is not null)
        {
            this.UpdateSettingsAccountSummary(this.ActiveWorkspace);
        }
    }

    private async Task StartDirectChatFromProfileAsync(Guid memberId)
    {
        if (this.ActiveWorkspace is not null)
        {
            await this.ActiveWorkspace.OpenDirectConversationWithMemberAsync(memberId).ConfigureAwait(true);
        }
    }

    private async Task RefreshActiveAccountAvatarAsync(IProfileWorkspaceSession session)
    {
        (OpStatus status, MemberProfileModel? profile) = await session.GetMemberProfileAsync(null).ConfigureAwait(true);
        this.ActiveAccountAvatarBytes = status == OpStatus.Ok ? profile?.AvatarBytes : null;
    }
}
