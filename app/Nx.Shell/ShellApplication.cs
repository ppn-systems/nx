// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.UI.Storage.LocalStore.Database;
using System.Threading;
using System.Threading.Tasks;
using System.ComponentModel;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Nx.Shell.Faults;
using Nx.Shell.Platform;
using Nx.Shell.Platform.ContentProtection;
using Nx.Shell.Platform.Desktop;
using Nx.Shell.Platform.Files;
using Nx.Shell.Platform.Protection;
using Nx.Shell.Platform.Vault;
using Nx.Shell.Push;
using Nx.Shell.Services.Connection;
using Nx.Shell.Services.Storage;
using Nx.Shell.Theme;
using Nx.Shell.Updates;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Sessions.Abstractions;
using Nx.UI.Components.Media;
using Nx.UI.Components.Services;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Components.Windows;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Storage;
using Nx.UI.Core.Updates.Abstractions;
using Nx.UI.Storage;
using Nx.UI.Storage.LocalStore.ScopeKeys;
using Nx.UI.Storage.Preferences;
using Nx.UI.Storage.Privacy;
using Nx.UI.Storage.Trust;
using Nx.UI.ViewModels.Shell;

namespace Nx.Shell;

/// <summary>
/// Shared Avalonia application entry point for all Nx client heads.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage(
    "Design",
    "CA1001:Types that own disposable fields should be disposable",
    Justification = "The shell view model lives for the whole process lifetime, exactly as when it was created by the former static factory.")]
public sealed class ShellApplication : Application
{
    private AppShellViewModel? _shellViewModel;
    private ServerConnectionGateway? _gateway;
    private AppShellView? _rootView;
    private Window? _mainWindow;

    /// <summary>The preferences file; <see langword="null"/> is the per-user one.</summary>
    internal string? PreferencesFilePath { get; init; }

    /// <summary>The exception boundary of the process, installed by <see cref="Initialize"/>.</summary>
    internal UIFaultBoundary? FaultBoundary { get; private set; }

    /// <summary>Tells the shell whether the app is in front.</summary>
    public void SetAppInFront(bool isInFront)
    {
        _shellViewModel?.SetAppInFront(isInFront);
        if (!isInFront)
        {
            // A phone may end the app without a word: what was removed leaves the disk now.
            _ = _gateway?.LocalData.CheckpointOpenStoresAsync();
        }
    }

    /// <inheritdoc />
    public override void Initialize()
    {
        // First thing on every head, so that a failure anywhere later is already caught and recorded.
        this.FaultBoundary ??= new UIFaultBoundary(
            Dispatcher.UIThread,
            new FaultTraceFile(Path.Combine(ClientStoragePaths.AppDataRootDirectory, "faults.log")),
            () => _shellViewModel?.NotifyConnectionFailure(),
            () => _shellViewModel?.NotifyUnexpectedFailure(),
            () => _shellViewModel?.NotifyNotAllowed());
        ClientTheme.Install(this);

        // Read here, before any window or view exists: the load the shell does later would show a frame in another theme.
        this.ApplyThemePreference(new JsonFileUserPreferencesStore(this.PreferencesFilePath).ReadTheme());
    }

    /// <inheritdoc />
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Reliability",
        "CA2000:Dispose objects before losing scope",
        Justification = "The desktop shell lives as long as the app and is disposed when the lifetime ends.")]
    public override void OnFrameworkInitializationCompleted()
    {
        UIDispatcher dispatcher = new();
        LocalizationService localization = new();
        JsonFileKnownHostStore knownHosts = new();
        ISessionTokenVault vault = SessionTokenVaultFactory.Create();
        ServerConnectionGateway gateway = CreateGateway(knownHosts, vault, ScopeKeyStoreFactory.Create(), localization);
        _gateway = gateway;

        // What an earlier version left of its local data goes; nothing of it is read again.
        _ = Task.Run(static () => OldStoreSweep.Run(ClientStoragePaths.ScopesDirectory));
        JsonFileUserPreferencesStore preferencesStore = new(this.PreferencesFilePath);
        JsonFilePrivacyAckStore privacyAckStore = new();
        LocalStorageUsageService storageService = new();

        DesktopStartupRegistrationService startupService = new();
        DesktopNotificationSoundPlayer notificationService = new();
        DesktopFilePickerService desktopFiles = DesktopFilePickerService.CreateForShell(
            () => (TopLevel?)_mainWindow ?? TopLevel.GetTopLevel(_rootView),
            message => Dispatcher.UIThread.Post(() => _shellViewModel?.NotifyFileRejected(message)),
            localization);
        VideoPlaybackService videoPlayback = VideoPlaybackService.CreateForShell(() => (TopLevel?)_mainWindow ?? TopLevel.GetTopLevel(_rootView));
        videoPlayback.SweepAllScopes();
        // The sweep above also removes what an earlier build left in the scope folders of a phone.
        (IFilePickerService filePickerService, videoPlayback) =
            PhoneFileServices.Choose(desktopFiles, videoPlayback, PhoneFileHandoffHost.Handoff);
        DesktopScreenCaptureService screenCaptureService = new(() => _mainWindow, localization);
        ClipboardService clipboardService = new(() => (Visual?)_rootView ?? _mainWindow);

        IAppUpdateService appUpdateService = AppUpdateHost.Service
            ?? (OperatingSystem.IsWindows()
                ? new DesktopAppUpdateService(
                    () => Dispatcher.UIThread.Post(() => _shellViewModel?.QuitRequested?.Invoke()),
                    setupMissingMessage: () => localization.SettingsUpdateSetupMissing)
                : Nx.UI.Core.Updates.NullAppUpdateService.Instance);

        _shellViewModel = new AppShellViewModel(
            dispatcher,
            gateway,
            localization,
            preferencesStore,
            storageService,
            startupService,
            notificationService,
            screenCaptureService,
            clipboardService,
            filePickerService,
            videoPlayback: videoPlayback,
            privacyAckStore: privacyAckStore,
            privacyNoticeClients: gateway,
            desktopNotifier: DesktopHost.Notifier,
            appUpdateService: appUpdateService,
            deviceName: PhoneDeviceNameHost.Name);

        _ = appUpdateService.CheckForUpdatesAsync(userInitiated: false, System.Threading.CancellationToken.None);
        _ = _shellViewModel.RestoreLastSessionAsync();

        this.FollowShell(_shellViewModel);

        _rootView = CreateRootView(_shellViewModel);

        FontFamily defaultFont = new("avares://Avalonia.Fonts.Inter/Assets#Inter, Inter, Segoe UI, sans-serif");

        if (this.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _shellViewModel.QuitRequested = () => desktop.Shutdown();
            _shellViewModel.CanQuit = true;
            _mainWindow = new Window
            {
                Title = _shellViewModel.L.WindowTitle,
                Icon = LoadWindowIcon(),
                Width = 1320,
                Height = 840,
                MinWidth = 360,
                MinHeight = 560,
                FontFamily = defaultFont,
                Content = _rootView,
            };
            _ = DesktopShell.Attach(
                this,
                _mainWindow,
                _shellViewModel,
                desktop,
                hasTray: OperatingSystem.IsWindows() || OperatingSystem.IsMacOS(),
                this.TryGetFeature<IActivatableLifetime>(),
                DesktopHost.Instance,
                gateway.LocalData.CheckpointOpenStoresAsync);
            _mainWindow.Opened += (_, _) => ContentProtectionHost.Reapply();
            AppForegroundBinder.BindWindow(_mainWindow, this.SetAppInFront);
            DesktopShell.Place(desktop, _mainWindow, _shellViewModel, DesktopHost.StartsInTray);
            if (!ContentProtectionHost.IsInstalled)
            {
                IContentProtectionService desktopService = DesktopContentProtectionService.CreateForCurrentOs(() => _mainWindow);
                ContentProtectionHost.Service = desktopService;
                if (desktopService is DesktopContentProtectionService concrete)
                {
                    PhotoViewerWindow.DefaultCaptureProtection = concrete.ApplyToWindow;
                }
            }
        }
        else if (this.ApplicationLifetime is ISingleViewApplicationLifetime singleView)
        {
            _shellViewModel.SetCompactLayout(true);
            _shellViewModel.Settings.IsPhone = true;
            _shellViewModel.ActiveWorkspace?.BackToConversationListCommand.Execute(null);
            _rootView.FontFamily = defaultFont;
            singleView.MainView = _rootView;
            if (this.TryGetFeature<IActivatableLifetime>() is { } activatable)
            {
                AppForegroundBinder.BindLifetime(activatable, this.SetAppInFront);
            }
        }

        // Lives for the whole process lifetime: the shell view model holds its subscription.
        _ = new ContentProtectionBinder(_shellViewModel, ContentProtectionHost.Apply);
        this.ApplyContentProtectionLevel();

        // Last: the restore has started and the layout is set, so a tapped notification waits or opens on top of them.
        AppShellViewModel shell = _shellViewModel;
        PushTapRelay.Shared.Connect(dispatcher, target => _ = shell.OpenPushTargetAsync(target));
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// The gateway with what hangs on its parts: a damaged list of known servers is rebuilt from the vault's pins, and a
    /// sign-in by hand first sets aside what a lost key protected.
    /// </summary>
    internal static ServerConnectionGateway CreateGateway(
        JsonFileKnownHostStore knownHosts,
        ISessionTokenVault vault,
        FileScopeKeyStore? scopeKeys,
        LocalizationService? localization = null,
        TimeProvider? time = null,
        Func<string, string, ISocketSession>? socketFactory = null)
    {
        Func<bool, CancellationToken, Task>? prepareVault = vault is FileSessionTokenVault file
            ? (databaseOpen, ct) => LostKeyRecovery.RunAsync(file, scopeKeys, databaseOpen, ct)
            : null;
        ServerConnectionGateway gateway = new(knownHosts, socketFactory ?? ServerConnectionGateway.CreateSocket, time, localization, scopeKeys, vault, prepareVault);
        knownHosts.ReadConfirmedPins = gateway.ReadConfirmedPinsAsync;
        return gateway;
    }

    /// <summary>The root view over <paramref name="shell"/>, following the on-screen keyboard for as long as the process.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Reliability",
        "CA2000:Dispose objects before losing scope",
        Justification = "The root view follows the keyboard for as long as the process.")]
    internal static AppShellView CreateRootView(AppShellViewModel shell)
    {
        AppShellView root = new() { DataContext = shell };
        _ = KeyboardBinder.Bind(root);
        return root;
    }

    /// <summary>
    /// Follows what <paramref name="shell"/> chooses from now on and loads its preferences. Its theme is not applied
    /// before they are loaded: until then it is only the default, and <see cref="Initialize"/> applied the stored one.
    /// </summary>
    internal void FollowShell(AppShellViewModel shell)
    {
        _shellViewModel = shell;
        shell.PropertyChanged += this.OnShellPropertyChanged;
        shell.L.LocaleChanged += this.OnLocaleChanged;
        _ = this.LoadPreferencesAsync(shell);
    }

    private void ApplyContentProtectionLevel()
    {
        if (_shellViewModel?.ActiveWorkspace is { } workspace)
        {
            workspace.Room.ContentProtection = ContentProtectionHost.Service.Level;
        }
    }

    private async System.Threading.Tasks.Task LoadPreferencesAsync(AppShellViewModel shell)
    {
        await shell.Settings.LoadAsync().ConfigureAwait(true);
        this.ApplyThemePreference(shell.ThemePreference);
        this.OnLocaleChanged();
    }

    private void OnLocaleChanged()
    {
        if (_mainWindow is not null && _shellViewModel is not null)
        {
            _mainWindow.Title = _shellViewModel.L.WindowTitle;
        }
    }

    private void OnShellPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_shellViewModel is not null
            && string.Equals(e.PropertyName, nameof(AppShellViewModel.ThemePreference), StringComparison.Ordinal))
        {
            this.ApplyThemePreference(_shellViewModel.ThemePreference);
        }

        if (_shellViewModel is not null
            && string.Equals(e.PropertyName, nameof(AppShellViewModel.ActiveWorkspace), StringComparison.Ordinal))
        {
            this.ApplyContentProtectionLevel();
        }
    }

    private static WindowIcon LoadWindowIcon()
    {
        using Stream stream = BrandLogoAssets.OpenIcoStream();
        return new WindowIcon(stream);
    }

    private void ApplyThemePreference(ThemePreference preference)
        => this.RequestedThemeVariant = preference switch
        {
            ThemePreference.Light => ThemeVariant.Light,
            ThemePreference.Dark => ThemeVariant.Dark,
            ThemePreference.System => ThemeVariant.Default,
            _ => ThemeVariant.Default,
        };
}
