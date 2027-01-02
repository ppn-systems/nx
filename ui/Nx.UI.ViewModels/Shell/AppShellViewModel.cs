// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.Releases.Branding;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Contacts.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.SignIn.Abstractions;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Core.Text;
using Nx.UI.Core.Text.Search;
using Nx.UI.Core.Updates.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Onboarding;
using Nx.UI.ViewModels.Performance;
using Nx.UI.ViewModels.Settings;
using Nx.UI.ViewModels.Shell.Notifications;
using Nx.UI.ViewModels.Shell.Scopes;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Pictures;
using Nx.UI.ViewModels.Workspace.Profile;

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
    private readonly IdleLockMonitor _idleLockMonitor;
    private readonly IFilePickerService _filePickerService;
    private readonly IScreenCaptureService _screenCaptureService;
    private readonly ScreenshotAttachmentFactory _screenshotFactory;
    private readonly WorkspaceScopeRegistry _scopes;
    private readonly PrivacyGateCoordinator _privacyGate;
    private readonly ShellPreferencesApplier _preferences;
    private readonly WorkspaceFactory _workspaceFactory;
    private readonly PictureBudget _pictures = new();
    private readonly ShellToastRouter _toasts;
    private readonly EndedSessionNotice _endedSessions;
    private readonly IServerConnectionGateway _gateway;
    private bool _disposed;

    // Accounts the server ended whose scope is still closing: they count as remaining for one ending at the same time.
    private int _endingByServer;

    /// <summary>Initializes a new <see cref="AppShellViewModel"/>.</summary>
    public AppShellViewModel(
        IUIDispatcher dispatcher,
        IServerConnectionGateway connectionGateway,
        LocalizationService localization,
        IUserPreferencesStore preferencesStore,
        IStorageUsageService storageService,
        IStartupRegistrationService startupService,
        INotificationSoundPlayer notificationService,
        IScreenCaptureService screenCaptureService,
        IClipboardService clipboardService,
        IFilePickerService filePickerService,
        TimeProvider? time = null,
        TimeSpan? idleLockTimeout = null,
        IVideoPlaybackFactory? videoPlayback = null,
        IPrivacyAckStore? privacyAckStore = null,
        IPrivacyNoticeClientSource? privacyNoticeClients = null,
        int privacyNoticeVersion = PrivacyNoticeContent.CurrentVersion,
        IDesktopNotifier? desktopNotifier = null,
        Func<TimeSpan>? sinceBoot = null,
        IAppUpdateService? appUpdateService = null,
        string? deviceName = null,
        string? operatingSystem = null)
    {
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
        _sinceBoot = sinceBoot ?? SuspendAwareClock.SinceBoot;
        _screenshotFactory = new ScreenshotAttachmentFactory(_loc);
        _filePickerService = filePickerService;
        _screenCaptureService = screenCaptureService;
        _idleLockMonitor = new IdleLockMonitor(_time, idleLockTimeout);

        _loc.LocaleChanged += this.OnLocaleChanged;

        _scopes = new WorkspaceScopeRegistry(
            videoPlayback,
            privacyNoticeClients,
            () => this.ActiveWorkspace,
            scopeKey => _ = this.SwitchToScope(scopeKey),
            this.OnServerRailChanged,
            _time);

        // Without a store and a client source the gate is disabled: it always lets the workspace through.
        this.PrivacyNotice = PrivacyGateCoordinator.CreateGate(_loc, privacyAckStore, privacyNoticeClients, _time, privacyNoticeVersion);
        this.RequiredPassword = new RequiredPasswordViewModel(_loc);
        _privacyGate = new PrivacyGateCoordinator(
            this.PrivacyNotice,
            _time,
            privacyNoticeClients,
            this.AttachSessionAsync,
            () => this.SignOutActiveScopeCommand.ExecuteAsync(null),
            value => this.IsShowingChooseServer = value,
            () => this.ActiveWorkspace is not null,
            this.OnHeldSignOut,
            () => _ = this.ServeInPlaceOfSignedOutAsync(),
            this.WaitForGateAsync,
            this.ForgetRestored,
            this.RequiredPassword,
            _dispatcher,
            this.OnHeldSessionEnded);
        this.PrivacyNotice.PropertyChanged += this.OnPrivacyNoticeChanged;
        this.RequiredPassword.PropertyChanged += this.OnRequiredPasswordChanged;

        IAppUpdateService effectiveUpdateService = appUpdateService ?? Nx.UI.Core.Updates.NullAppUpdateService.Instance;

        this.ChooseServer = new ChooseServerViewModel(
            connectionGateway,
            _loc,
            this.OnMemberSignedInAsync,
            this.CancelAddServer,
            effectiveUpdateService.NotifyProtocolVersionMismatch);

        this.Keeper = new PreferencesKeeper(preferencesStore, startupService.IsOnByDefault);
        this.Keeper.Changed += this.OnPreferencesChanged;
        this.Settings = new SettingsViewModel(
            _loc,
            this.Keeper,
            storageService,
            _time,
            this.SyncActiveWorkspaceAsync,
            startupService,
            this.LockWorkspaceNow,
            () => _toasts!.ShowTestNotification(),
            this.ChangeActiveAccountPasswordAsync,
            this.ShowAddServer,
            this.AskSignOut,
            effectiveUpdateService,
            _dispatcher);
        this.Settings.PreferencesChanged += this.OnPreferencesChanged;
        this.Settings.PropertyChanged += this.OnSettingsPropertyChanged;
        this.Settings.Updates.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(AppUpdateViewModel.IsBannerVisible) or nameof(AppUpdateViewModel.Snapshot))
            {
                this.OnPropertyChanged(nameof(this.IsUpdateBannerVisible));
            }
        };
        this.Settings.OrganizationLogo = new OrganizationLogoViewModel(_loc, _filePickerService);
        this.Performance = new PerformanceViewModel(
            _loc,
            _time,
            _dispatcher,
            clipboardService,
            () => this.ActiveWorkspace,
            this.Settings.Close,
            () => this.Settings.IsOpen,
            new PerformanceDevice(ClientBrand.BuildVersion, deviceName, operatingSystem ?? RuntimeInformation.OSDescription, Environment.ProcessorCount));
        this.Settings.Performance = this.Performance;

        this.Toast = new NotificationToastViewModel(
            notificationService,
            this.SwitchToScope,
            this.OpenToastRoomAsync,
            () => this.Settings.IsOpen = false);
        _endedSessions = new EndedSessionNotice(this.Toast, _loc, this.SignInAgain);

        _alerts = this.CreateDesktopAlerts(desktopNotifier);
        _toasts = new ShellToastRouter(
            this.Toast,
            _loc,
            this.Settings,
            () => this.ActiveWorkspace,
            () => this.IsWorkspaceLocked,
            () => this.IsAppInFront,
            _alerts);

        _preferences = new ShellPreferencesApplier(
            this.ChooseServer,
            this.Toast,
            _scopes,
            () => this.ThemePreference,
            theme => this.ThemePreference = theme,
            this.Settings);

        this.Profile = new ProfileDialogViewModel(
            _loc,
            _filePickerService,
            () => this.ProfileWorkspace?.Session,
            () => this.ProfileWorkspace?.Account,
            this.OnOwnProfileUpdated,
            this.StartDirectChatFromProfileAsync,
            id => this.ActiveWorkspace?.Contacts.GetRelationship(id).Kind ?? ContactRelationshipKind.Friend,
            id => ProfileDialogFactory.AddFriendAsync(this.ActiveWorkspace, _loc, id),
            _time);

        _workspaceFactory = new WorkspaceFactory(
            _dispatcher,
            _loc,
            _filePickerService,
            _time,
            clipboardService,
            videoPlayback,
            _scopes.RefreshRailBadges,
            _toasts.NotifyIncomingMessage,
            memberId => this.Profile.OpenMemberProfileAsync(memberId),
            this.CaptureScreenAsync,
            _toasts.NotifyDueReminder,
            _toasts.NotifyDueTask,
            _pictures,
            (scopeKey, board) => this.Keeper.RememberCustomerView(scopeKey, board),
            (scopeKey, pipeline, listsOne) => this.Keeper.RememberCustomerPipeline(scopeKey, pipeline, listsOne));
    }

    // Nothing once the shown account's scope was removed (a sign-out still waiting) or another one took its place. While
    // the old scope of a replacement closes, this is still the old workspace; AttachSessionAsync drops the profile after.
    private WorkspaceViewModel? ProfileWorkspace
        => this.ActiveWorkspace is { } shown
            && _scopes.TryGet(shown.Account.ScopeKey, out WorkspaceViewModel? attached)
            && ReferenceEquals(attached, shown)
                ? shown
                : null;

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>Application update status and banner actions.</summary>
    public AppUpdateViewModel Updates => this.Settings.Updates;

    /// <summary>Whether the top shell update banner should be displayed.</summary>
    public bool IsUpdateBannerVisible =>
        this.Updates.IsBannerVisible && (!this.Settings.IsOpen || this.Updates.Snapshot.IsMandatory);

    /// <summary>Servers/accounts pinned on the navigation rail.</summary>
    public ObservableRangeList<ServerRailItemViewModel> Servers => _scopes.Servers;

    /// <summary>Choose-Server, SSH TOFU, and Sign-In ViewModel.</summary>
    public ChooseServerViewModel ChooseServer { get; }

    /// <summary>Blocking privacy notice acknowledgement gate shown before a workspace is attached.</summary>
    public PrivacyNoticeGateViewModel PrivacyNotice { get; }

    /// <summary>The screen that holds an account with a temporary password before its workspace is attached.</summary>
    public RequiredPasswordViewModel RequiredPassword { get; }

    /// <summary>In-app notification toast banner.</summary>
    public NotificationToastViewModel Toast { get; }

    /// <summary>Multi-category Settings dialog ViewModel.</summary>
    public SettingsViewModel Settings { get; }

    /// <summary>The preferences, and what the app keeps with them.</summary>
    public PreferencesKeeper Keeper { get; }

    /// <summary>The measurement of how smooth the app runs, a page of the settings.</summary>
    public PerformanceViewModel Performance { get; }

    /// <summary>User and colleague profile dialog ViewModel.</summary>
    public ProfileDialogViewModel Profile { get; }

    /// <summary>Downloaded avatar image bytes for the active signed-in user, or <see langword="null"/> to fall back to initials.</summary>
    [ObservableProperty]
    public partial byte[]? ActiveAccountAvatarBytes { get; set; }

    /// <summary>Active workspace scope, or <see langword="null"/> when onboarding.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveAccountDisplayName))]
    [NotifyPropertyChangedFor(nameof(ActiveAccountInitials))]
    [NotifyPropertyChangedFor(nameof(ActiveAccountColorIndex))]
    [NotifyPropertyChangedFor(nameof(ActiveOrganizationName))]
    public partial WorkspaceViewModel? ActiveWorkspace { get; set; }

    /// <summary>True when showing the Choose-Server onboarding screen.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShowingClosedData))]
    [NotifyPropertyChangedFor(nameof(IsShowingWorkspace))]
    [NotifyPropertyChangedFor(nameof(IsUpdateBannerVisible))]
    [NotifyPropertyChangedFor(nameof(IsShowingSignInForm))]
    [NotifyPropertyChangedFor(nameof(IsShowingStartScreen))]
    public partial bool IsShowingChooseServer { get; set; } = true;

    /// <summary>True when the workspace is locked manually or due to idle timeout.</summary>
    [ObservableProperty]
    public partial bool IsWorkspaceLocked { get; set; }

    /// <summary>Selected Light/Dark/System theme preference.</summary>
    [ObservableProperty]
    public partial ThemePreference ThemePreference { get; set; } = ThemePreference.System;

    /// <summary>True when running in a desktop lifetime that supports quitting.</summary>
    [ObservableProperty]
    public partial bool CanQuit { get; set; }

    /// <summary>True when running on a narrow mobile or compact viewport.</summary>
    [ObservableProperty]
    public partial bool IsCompactLayout { get; set; }

    /// <summary>Empties the decoded pictures the views keep; the shell view says how.</summary>
    public Action<bool>? ForgetDecodedPictures
    {
        get => _pictures.ForgetDecoded;
        set => _pictures.ForgetDecoded = value;
    }

    /// <summary>False while nobody can see the app; see <see cref="SetAppInFront"/>.</summary>
    public bool IsAppInFront { get; private set; } = true;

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

        // Locked first: closing Settings must not show the workspace for a moment.
        this.IsWorkspaceLocked = true;
        this.Settings.IsOpen = false;
        return true;
    }

    /// <summary>
    /// Attaches an isolated <see cref="IWorkspaceSession"/> scope, loads it and activates it. Nothing is activated when the
    /// scope ended while loading, a later attach of the same account started, the account was signed out, or the shell was
    /// disposed.
    /// A load that throws leaves no scope behind.
    /// </summary>
    /// <remarks>
    /// Ownership: from this call on the shell owns <paramref name="session"/> and disposes it exactly once, however the
    /// attach ends. A caller releases only a session it never passed here.
    /// </remarks>
    public Task AttachSessionAsync(IWorkspaceSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return this.AttachAsync(session, this.ScreenAllowance(session));
    }

    // Without the screen the account only joins the rail: the shown one, the lock, the idle time and the last sign-in stay.
    [SuppressMessage(
        "Reliability",
        "CA2000:Dispose objects before losing scope",
        Justification = "The registry owns the scope and disposes it on replacement, removal and shell disposal.")]
    // attached is run when the workspace stands, on the screen or on the rail, in the same turn as it is put there.
    private async Task AttachAsync(IWorkspaceSession session, int? allowedAt, Action? attached = null)
    {
        if (session is ILocalDataWorkspaceSession { IsLocalDataOpen: false })
        {
            await this.HoldClosedAsync(session, allowedAt).ConfigureAwait(true);
            return;
        }

        string scopeKey = session.Account.ScopeKey;
        bool isRestoredForPushTarget = ReferenceEquals(session, _restoredForPushTarget);
        if (isRestoredForPushTarget)
        {
            _restoredForPushTarget = null;
        }

        object claim = _scopes.Claim(scopeKey);
        WorkspaceViewModel? workspace = null;
        try
        {
            await _scopes.DisposeScopeAsync(scopeKey).ConfigureAwait(true);

            // After the old scope closed, so that a profile opened while it was closing goes too.
            this.Profile.ForgetAccount(scopeKey);
            if (!_disposed && _scopes.IsLatest(scopeKey, claim))
            {
                workspace = _workspaceFactory.Create(session, this.Settings.ToPreferences(), this.IsCompactLayout);
                workspace.MessageTimeline.MessagesRemoved += removal => _alerts?.Withdraw(session.Account.ScopeKey, removal);
            }
        }
        finally
        {
            // Without a workspace no scope will ever dispose the session.
            if (workspace is null)
            {
                await _privacyGate.ReleaseAsync(session).ConfigureAwait(true);
            }
        }

        if (workspace is null)
        {
            return;
        }

        // Not in view until it is the one shown.
        workspace.Navigation.IsInView = false;
        workspace.OrganizationProfileApplied += this.OnOrganizationProfileApplied;
        WorkspaceScope scope = new(workspace, _dispatcher, this.OnSessionEnded, this.OnSessionReconnected);
        if (session is ILocalDataWorkspaceSession)
        {
            scope.LastAlive = this.MarkNow();
            this.StartWatch();
        }

        _scopes.Set(scope);
        scope.Watch();

        bool isFromStore;
        try
        {
            isFromStore = await workspace.LoadStoredAsync().ConfigureAwait(true);

            // With nothing stored there is nothing to show before the server's lists, and a failure ends the scope.
            if (!isFromStore)
            {
                await workspace.LoadServerAsync(renderedFromCache: false).ConfigureAwait(true);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && this.IsAbandoned(scope, claim))
        {
            // The load failed because its scope is already gone or replaced; whoever did that sets the shell state.
            return;
        }
        catch (Exception)
        {
            this.EndStartScreen();
            await this.RemoveScopeAsync(scopeKey, signOut: false, endedByServer: false).ConfigureAwait(true);
            throw;
        }

        if (this.IsAbandoned(scope, claim))
        {
            return;
        }

        scope.IsLoading = false;
        scope.IsReadingServer = isFromStore;

        // Asked after the load: the member may have signed in, out or elsewhere while it ran.
        if (allowedAt is { } actions && actions != _memberActions)
        {
            this.ShowOnRail(scopeKey);
            if (isFromStore)
            {
                _ = this.ReadServerBehindAsync(scope);
            }

            attached?.Invoke();
            return;
        }

        _scopes.RebuildServerRail(scopeKey);

        // Told once, after the lock is decided.
        bool isByItself;
        using (this.HoldInView())
        {
            this.ActiveWorkspace = workspace;
            this.UpdateSettingsAccountSummary(workspace);
            this.ClosedAccount = null;

            // Behind the screen the member opened, when the account came back by itself.
            this.IsShowingChooseServer = _isAddingServer && this.IsShowingChooseServer && !isRestoredForPushTarget
                && allowedAt is not null && session is ILocalDataWorkspaceSession;

            // An account that came back by itself is no sign of a member: the lock stays and the idle time counts.
            isByItself = isRestoredForPushTarget || (allowedAt is not null && session is ILocalDataWorkspaceSession);
            this.IsWorkspaceLocked = this.IsWorkspaceLocked && isByItself;
            if (isByItself)
            {
                // Evaluated before the activity is recorded.
                _ = this.EvaluateIdleLock();
            }
        }

        if (!isByItself || session is not ILocalDataWorkspaceSession)
        {
            _idleLockMonitor.RecordActivity();
        }

        this.ChooseServer.CanCancel = _scopes.Count > 0;
        _endedSessions.Forget(scopeKey);
        this.Keeper.RecordLastSignIn(session.Account.Server.DisplayHost, SignInSlug(session.Account), session.Account.Email);
        _scopes.RefreshRailBadges();
        _ = this.RefreshActiveAccountAvatarAsync(session);
        this.EndStartScreen();
        _ = this.TryOpenPushTargetAsync();
        this.GoOnRestoring();
        if (isFromStore)
        {
            _ = this.ReadServerBehindAsync(scope);
        }

        attached?.Invoke();
    }

    // The server's lists behind a workspace that shows the stored ones. Nothing of it is thrown: the stored lists stay,
    // and the next connection reads them again. A scope that was closed meanwhile is left to whoever closed it.
    private async Task ReadServerBehindAsync(WorkspaceScope scope)
    {
        try
        {
            await scope.Workspace.LoadServerAsync(renderedFromCache: true).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The session went while it was read, or a list could not be had.
        }

        scope.IsReadingServer = false;
        if (!_disposed && _scopes.IsAttached(scope))
        {
            // A tapped notification may have waited for these lists.
            await this.TryOpenPushTargetAsync().ConfigureAwait(true);
        }
    }

    private static string SignInSlug(ServerAccountDescriptor account)
        => string.IsNullOrWhiteSpace(account.OrganizationSlug) ? account.OrganizationName : account.OrganizationSlug;

    // The choose-server screen for an account the server signed out; the other accounts stay signed in.
    private void SignInAgain(ServerAccountDescriptor account)
    {
        this.ShowAddServer();

        // Cleared first: a server pinned on the screen for another account must not receive this one's password.
        this.ChooseServer.ClearRememberedAccount();
        if (this.Settings.RememberLastSignIn)
        {
            this.ChooseServer.ApplyRememberedAccount(account.Server.DisplayHost, SignInSlug(account), account.Email);
        }

        this.ChooseServer.ShowSessionEndedNotice();
    }

    private bool IsAbandoned(WorkspaceScope scope, object claim)
        => _disposed || !_scopes.IsAttached(scope) || !_scopes.IsLatest(scope.ScopeKey, claim);

    private void OnSessionEnded(WorkspaceScope scope)
    {
        if (_disposed || !_scopes.IsAttached(scope))
        {
            return;
        }

        _ = this.RemoveEndedScopeAsync(scope.ScopeKey);
    }

    private void OnSessionReconnected(WorkspaceScope scope)
    {
        if (_disposed)
        {
            return;
        }

        _ = _privacyGate.RecheckAsync(scope.ScopeKey);

        // A restored account is shown before its connection is up, so the first read of its own picture can have failed.
        if (this.ActiveAccountAvatarBytes is null && ReferenceEquals(this.ActiveWorkspace, scope.Workspace))
        {
            _ = this.RefreshActiveAccountAvatarAsync(scope.Workspace.Session);
        }
    }

    private async Task RemoveEndedScopeAsync(string scopeKey)
    {
        try
        {
            await this.RemoveScopeAsync(scopeKey, signOut: false, endedByServer: true).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Removing an ended scope never surfaces an exception to the UI thread.
        }
    }

    /// <summary>Opens the Profile dialog for the active signed-in user.</summary>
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

    /// <summary>Tells every workspace whether the app is in front; until a head says otherwise it is.</summary>
    public void SetAppInFront(bool isInFront)
    {
        // First: a sleep or a long time in the background must close the data before anything of it is shown.
        if (isInFront)
        {
            this.CheckLocalData();
        }

        // Before any workspace is told it is in view: a return after the idle time shows the lock, not the room.
        if (isInFront)
        {
            _ = this.EvaluateIdleLock();
        }

        // After both: nothing of what a new connection brings arrives before the data closed or the lock stands.
        if (isInFront)
        {
            this.CheckConnections();
        }

        this.IsAppInFront = isInFront;
        if (!isInFront)
        {
            this.Performance.Stop();
        }

        this.TellWhoIsInView();
        _pictures.SetInFront(isInFront);
        if (isInFront)
        {
            _alerts?.Clear();
            this.Updates.CheckIfDue();
        }
    }

    /// <summary>Opens the Settings dialog at the specified <paramref name="section"/>.</summary>
    [RelayCommand]
    private void OpenSettingsSection(SettingsSection section) => this.Settings.OpenAt(section);

    /// <summary>Opens the mobile full-screen Settings category menu.</summary>
    [RelayCommand]
    private void OpenMobileSettingsMenu()
    {
        this.Settings.IsMobileSectionDetailOpen = false;
        this.Settings.IsOpen = true;
    }

    /// <summary>Exits the desktop application when supported.</summary>
    [RelayCommand]
    private void QuitApplication() => this.QuitRequested?.Invoke();

    partial void OnThemePreferenceChanged(ThemePreference value) => this.Settings.SyncThemeFromShell(value);

    /// <summary>Toggles between Vietnamese and English localization live.</summary>
    [RelayCommand]
    private void ToggleLocale() => _loc.ToggleLocale();

    /// <summary>Opens the Choose-Server screen to add another organization/server scope.</summary>
    [RelayCommand]
    private void ShowAddServer()
    {
        this.EndStartScreen();
        this.ChooseServer.CanCancel = !this.HasNoAccount;
        _isAddingServer = !this.HasNoAccount;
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

        this.OnMemberSignedOut(this.ActiveWorkspace.Account.ScopeKey);

        // Before the sign-out, which takes its time: the app may be ended meanwhile.
        _ = this.ActiveWorkspace.StoreDraftAsync();
        await this.RemoveScopeAsync(this.ActiveWorkspace.Account.ScopeKey, signOut: true, endedByServer: false).ConfigureAwait(true);
        _ = this.ServeInPlaceOfSignedOutAsync();
    }

    private async Task RemoveScopeAsync(string scopeKey, bool signOut, bool endedByServer)
    {
        // Before the sign-out is waited for: the dialog closes at once.
        this.Profile.ForgetAccount(scopeKey);
        this.DropMeasurementOf(scopeKey);
        if (endedByServer)
        {
            this.Keeper.ForgetCustomerView(scopeKey);
        }

        // Read before the scope goes. A single account that ends leaves the screen as it always did.
        WorkspaceViewModel? ended = null;
        bool anotherRemains = false;
        if (endedByServer && _scopes.TryGet(scopeKey, out ended))
        {
            anotherRemains = _scopes.Count > 1 || _endingByServer > 0;
            _endingByServer++;
        }

        RemovedScope? outcome;
        try
        {
            outcome = await _scopes.RemoveAsync(scopeKey, signOut).ConfigureAwait(true);
        }
        finally
        {
            if (ended is not null)
            {
                _endingByServer--;
            }
        }

        if (outcome is not { } removed)
        {
            return;
        }

        // A later attach of the same account was shown while this scope closed: leave it on screen.
        if (_scopes.TryGet(scopeKey, out WorkspaceViewModel? later) && ReferenceEquals(later, this.ActiveWorkspace))
        {
            return;
        }

        if (ended is not null)
        {
            if (removed.WasActive)
            {
                // Settings belongs to the account that was shown; nothing typed there reaches the next one.
                this.Settings.Close();
            }

            // A newer sign-in of the account that is still loading has taken it over.
            if ((anotherRemains || _endedSessions.IsUp) && !_scopes.Contains(scopeKey))
            {
                _endedSessions.Add(ended.Account, ended.OrganizationName, removed.WasActive);
            }
        }

        if (!removed.WasActive)
        {
            _scopes.RebuildServerRail(this.ActiveWorkspace?.Account.ScopeKey ?? string.Empty);
            _scopes.RefreshRailBadges();

            // A sign-in or restore the server ended before it was shown: say so on the screen that is still up. So too for
            // the last account, ended while the sign-out of the shown one still waits: that screen comes next.
            if (endedByServer && (removed.NextScopeKey is null || (removed.WasLoading && this.IsShowingChooseServer)))
            {
                this.ChooseServer.ShowSessionEndedNotice();
            }

            return;
        }

        this.ActiveWorkspace = null;

        // Whoever locked the app did not unlock it: the account that takes an ended one's place stays behind the lock.
        this.IsWorkspaceLocked = this.IsWorkspaceLocked && endedByServer && removed.NextScopeKey is not null;
        if (removed.NextScopeKey is { } nextScopeKey)
        {
            _scopes.RebuildServerRail(nextScopeKey);
            _ = this.ActivateScopeIfKnown(nextScopeKey);
        }
        else if (_closed.Count > 0)
        {
            this.ShowClosed(_closed.Values.First());
            this.RebuildRail();
        }
        else
        {
            this.ShowSignInScreen(endedByServer);
        }

        _scopes.RefreshRailBadges();
    }

    // No account is left: the sign-in screen, with what was remembered of the last sign-in.
    private void ShowSignInScreen(bool endedByServer)
    {
        _isAddingServer = false;
        _scopes.ClearServerRail();
        this.ChooseServer.CanCancel = false;
        UserPreferences prefs = this.Settings.ToPreferences();

        // Cleared first, remembered or not: a pinned server or a typed password on the screen is another account's.
        this.ChooseServer.ClearRememberedAccount();
        if (prefs.RememberLastSignIn)
        {
            this.ChooseServer.ApplyRememberedAccount(prefs.LastServerHost, prefs.LastOrganizationSlug, prefs.LastEmail);
        }

        this.IsShowingChooseServer = true;
        if (endedByServer)
        {
            this.ChooseServer.ShowSessionEndedNotice();
        }
    }

    private void LockWorkspaceNow()
    {
        if (this.ActiveWorkspace is null || this.IsShowingChooseServer)
        {
            return;
        }

        this.IsWorkspaceLocked = true;
        this.Settings.IsOpen = false;
    }

    /// <summary>Unlocks the workspace and resets the idle timer.</summary>
    [RelayCommand]
    public void UnlockWorkspace()
    {
        this.IsWorkspaceLocked = false;
        _idleLockMonitor.RecordActivity();
        _ = this.TryOpenPushTargetAsync();
    }

    /// <summary>Captures a screenshot with or without the Nx window chrome and attaches it to the composer.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    public async Task CaptureScreenAsync(bool includeAppWindow)
    {
        if (this.IsWorkspaceLocked || this.IsShowingChooseServer)
        {
            return;
        }

        // Taken before the first await: the room, or even the server, may change while the capture runs.
        Func<ChatAttachmentPreview, PickedMediaFile?, bool>? attach = this.ActiveWorkspace?.MessageComposer.Attachments.PrepareScreenshotAttachment();

        ScreenCaptureOutcome outcome = await _screenCaptureService.CaptureAsync(includeAppWindow).ConfigureAwait(true);
        if (!outcome.Succeeded)
        {
            return;
        }

        (ChatAttachmentPreview preview, PickedMediaFile? picked) = await _screenshotFactory.BuildAsync(outcome, includeAppWindow).ConfigureAwait(true);

        if (attach?.Invoke(preview, picked) == true)
        {
            _toasts.ShowCaptureSaved(preview.FileName);
        }
    }

    /// <summary>Tells the user that a picked file was rejected (for example, over the 50 MB limit) with an in-app toast.</summary>
    /// <param name="message">The localized reason.</param>
    public void NotifyFileRejected(string message)
        => _toasts.ShowFileRejected(message);

    /// <summary>Says that the server did not answer or the connection is gone.</summary>
    public void NotifyConnectionFailure()
        => _toasts.ShowFailure("ToastConnectionFailureTitle", "ToastConnectionFailureSubtitle");

    /// <summary>Says that the last action failed for an unexpected reason.</summary>
    public void NotifyUnexpectedFailure()
        => _toasts.ShowFailure("ToastUnexpectedFailureTitle", "ToastUnexpectedFailureSubtitle");

    /// <summary>Says that the server refused the last action: the member is not allowed to do it.</summary>
    public void NotifyNotAllowed()
        => _toasts.ShowFailure("OmnichannelErrorNoPermission", "ToastUnexpectedFailureSubtitle");

    /// <summary>Keeps what every composer holds; ends when it is stored. For an app that is about to end.</summary>
    public Task StoreDraftsAsync()
        => Task.WhenAll([.. _scopes.Values.Select(static workspace => workspace.StoreDraftAsync())]);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        this.Performance.Drop();
        this.Updates.Dispose();
        this.DropPushTarget();
        this.PrivacyNotice.PropertyChanged -= this.OnPrivacyNoticeChanged;
        this.RequiredPassword.PropertyChanged -= this.OnRequiredPasswordChanged;
        _loc.LocaleChanged -= this.OnLocaleChanged;
        this.Settings.PreferencesChanged -= this.OnPreferencesChanged;
        this.Keeper.Changed -= this.OnPreferencesChanged;
        this.Settings.PropertyChanged -= this.OnSettingsPropertyChanged;
        this.Settings.Detach();
        this.ChooseServer.Detach();

        await _scopes.DisposeAllAsync().ConfigureAwait(true);
        await this.DisposeClosedAsync().ConfigureAwait(true);
        await this.ReleaseWaitingAsync(static _ => true).ConfigureAwait(true);

        await _privacyGate.DisposeAsync().ConfigureAwait(true);
    }

    // The numbers go when the shown account does, not only once its workspace has left the screen.
    private void DropMeasurementOf(string scopeKey)
    {
        if (string.Equals(this.ActiveWorkspace?.Account.ScopeKey, scopeKey, StringComparison.Ordinal))
        {
            this.Performance.Drop();
        }
    }

    private bool ActivateScopeIfKnown(string scopeKey)
    {
        if (!_scopes.TryGet(scopeKey, out WorkspaceViewModel? target) || target is null)
        {
            return false;
        }

        this.ActiveWorkspace = target;
        this.UpdateSettingsAccountSummary(target);
        this.IsShowingChooseServer = false;
        _ = this.RefreshActiveAccountAvatarAsync(target.Session);
        _scopes.Activate(scopeKey);
        return true;
    }

    private void OnPreferencesChanged(UserPreferences prefs) => _preferences.Apply(prefs);

    // The name is on the rail, on the lock screen, on the phone's own page and in Settings.
    private void OnOrganizationProfileApplied(WorkspaceViewModel workspace)
    {
        string scopeKey = workspace.Account.ScopeKey;
        if (_disposed || !_scopes.TryGet(scopeKey, out WorkspaceViewModel? attached) || !ReferenceEquals(attached, workspace))
        {
            return;
        }

        if (this.Servers.Any(item => string.Equals(item.ScopeKey, scopeKey, StringComparison.Ordinal)))
        {
            _scopes.RebuildServerRail(this.ActiveWorkspace?.Account.ScopeKey ?? scopeKey);
        }

        if (ReferenceEquals(workspace, this.ActiveWorkspace))
        {
            this.OnPropertyChanged(nameof(this.ActiveOrganizationName));
            this.Settings.OrganizationName = workspace.OrganizationName;
        }
    }

    // A session held for a new password covered the screen, so it counts as the one the user was looking at.
    private void OnHeldSessionEnded(ServerAccountDescriptor account)
    {
        this.EndStartScreen();
        this.ForgetWaiting(account.ScopeKey);
        if (this.ActiveWorkspace is null)
        {
            this.ChooseServer.ShowSessionEndedNotice();
        }

        // A newer sign-in of an attached account that was held says nothing about the attached one.
        if ((this.ActiveWorkspace is not null || _endedSessions.IsUp) && !_scopes.Contains(account.ScopeKey))
        {
            _endedSessions.Add(account, account.OrganizationName, wasOnScreen: true);
        }
    }

    private void OnPrivacyNoticeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PrivacyNoticeGateViewModel.State))
        {
            return;
        }

        this.TellWhoIsInView();
        if (this.PrivacyNotice.IsBlocking)
        {
            this.EndStartScreen();
        }

        this.GoOnRestoring();
        if (!this.PrivacyNotice.IsBlocking)
        {
            _dispatcher.Post(() => _ = this.TryOpenPushTargetAsync());
        }
    }

    partial void OnActiveWorkspaceChanged(WorkspaceViewModel? value)
    {
        // The member changed account while a room was awaited.
        if (_pushTarget?.RoomDeadline is not null)
        {
            this.DropPushTarget();
        }

        if (value is not null)
        {
            this.ClosedAccount = null;
        }

        this.Profile.LeaveAccount();
        this.CancelSignOut();
        this.Performance.Drop();
        this.ActiveAccountAvatarBytes = null;
        this.Settings.Announcements = value?.Announcements;
        this.Settings.DeviceSessions = value?.DeviceSessions;
        if (this.Settings.OrganizationLogo is { } logo)
        {
            logo.Workspace = value;
        }

        _preferences.ShowStrangerMessages(value);
        this.TellWhoIsInView();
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

    private Task<(OpStatus Status, int MinPasswordLength)> ChangeActiveAccountPasswordAsync(
        string currentPassword,
        string newPassword,
        bool revokeOtherSessions)
        => this.ActiveWorkspace is null
            ? Task.FromResult((OpStatus.Unauthorized, 0))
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
        _isAddingServer = false;

        // The account behind this screen may have opened meanwhile.
        if (this.ClosedAccount is { } closed && !_closed.ContainsKey(closed.ScopeKey))
        {
            _ = this.SwitchToScope(closed.ScopeKey);
        }

        if (this.ActiveWorkspace is not null || this.ClosedAccount is not null)
        {
            this.IsShowingChooseServer = false;
        }
    }

    private void OnLocaleChanged()
    {
        this.OnPropertyChanged(nameof(this.LocaleDisplayName));
        _endedSessions.Relocalize();
        this.ClosedAccount?.Relocalize();
    }

    private void OnOwnProfileUpdated(MemberProfileModel profile)
    {
        // The dialog may show a colleague by now; their picture is not the account's.
        this.ActiveAccountAvatarBytes = profile.AvatarBytes
            ?? (this.Profile.IsOwnProfile ? this.Profile.Card.AvatarBytes : this.ActiveAccountAvatarBytes);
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
        if (!ReferenceEquals(this.ActiveWorkspace?.Session, session))
        {
            return;
        }

        this.ActiveAccountAvatarBytes = status == OpStatus.Ok ? profile?.AvatarBytes : null;
    }
}
