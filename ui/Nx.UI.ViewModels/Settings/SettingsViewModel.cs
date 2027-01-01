// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Core.Updates.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Performance;
using Nx.UI.ViewModels.Workspace.Notices;

namespace Nx.UI.ViewModels.Settings;

/// <summary>
/// ViewModel for the Zalo-style multi-category Settings dialog covering General, Account &amp; Security,
/// Privacy, Sync, Storage Management, Theme, Notification, Message, and Utilities.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly LocalizationService _loc;
    private readonly IUserPreferencesStore _preferencesStore;
    private readonly IStartupRegistrationService _startupService;
    private readonly TimeProvider _time;
    private readonly Func<Task> _onSyncNowRequested;
    private readonly Action? _onLockNowRequested;
    private readonly Action? _onTestNotificationRequested;
    private readonly Action? _onSwitchAccountRequested;
    private readonly Action? _onSignOutRequested;

    private bool _isApplyingSnapshot;

    // Until the stored preferences are loaded the screen holds defaults, and saving it would replace the file with them.
    // What is changed meanwhile waits here, to be laid over the loaded values.
    private bool _isLoaded;
    private readonly List<Func<UserPreferences, UserPreferences>> _changedBeforeLoad = [];
    private DateTimeOffset? _lastSyncedAtUtc;
    private string _lastServerHost = string.Empty;
    private string _lastOrganizationSlug = string.Empty;
    private string _lastEmail = string.Empty;
    private string _lastShownScopeKey = string.Empty;
    private bool _knowsItKeepsRunning;
    private bool _isOpenedAtSection;

    /// <summary>Initializes a new <see cref="SettingsViewModel"/>.</summary>
    public SettingsViewModel(
        LocalizationService localization,
        IUserPreferencesStore preferencesStore,
        IStorageUsageService storageService,
        TimeProvider time,
        Func<Task> onSyncNowRequested,
        IStartupRegistrationService startupService,
        Action? onLockNowRequested = null,
        Action? onTestNotificationRequested = null,
        Func<string, string, bool, Task<(OpStatus Status, int MinPasswordLength)>>? onChangePasswordRequested = null,
        Action? onSwitchAccountRequested = null,
        Action? onSignOutRequested = null,
        IAppUpdateService? appUpdateService = null,
        IUIDispatcher? dispatcher = null)
    {
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(preferencesStore);
        ArgumentNullException.ThrowIfNull(storageService);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(startupService);
        ArgumentNullException.ThrowIfNull(onSyncNowRequested);

        _loc = localization;
        _preferencesStore = preferencesStore;
        _startupService = startupService;
        _isApplyingSnapshot = true;
        this.StartOnSystemStartup = startupService.IsOnByDefault;
        _isApplyingSnapshot = false;
        _time = time;
        _onSyncNowRequested = onSyncNowRequested;
        this.Storage = new StorageSettingsViewModel(localization, storageService);
        this.Password = new PasswordChangeViewModel(localization, onChangePasswordRequested);
        this.Updates = new AppUpdateViewModel(localization, appUpdateService, dispatcher, time);
        _onLockNowRequested = onLockNowRequested;
        _onTestNotificationRequested = onTestNotificationRequested;
        _onSwitchAccountRequested = onSwitchAccountRequested;
        _onSignOutRequested = onSignOutRequested;

        _loc.LocaleChanged += this.OnLocaleChanged;
        this.SelectedLanguageIndex = _loc.Locale == AppLocale.Vietnamese ? 0 : 1;
        _lastSyncedAtUtc = _time.GetUtcNow();
    }

    private bool _isShowingStrangerMessages;

    /// <summary>The organization's logo card; set by the shell, which knows the shown account.</summary>
    [ObservableProperty]
    public partial OrganizationLogoViewModel? OrganizationLogo { get; set; }

    /// <summary>The shown account's announcements; set by the shell.</summary>
    [ObservableProperty]
    public partial AnnouncementsViewModel? Announcements { get; set; }

    /// <summary>The shown account's signed-in devices; set by the shell.</summary>
    [ObservableProperty]
    public partial DeviceSessionsViewModel? DeviceSessions { get; set; }

    /// <summary>The page that measures how smooth the app runs; set by the shell.</summary>
    [ObservableProperty]
    public partial PerformanceViewModel? Performance { get; set; }

    /// <summary>Raised when the member flips "messages from strangers", with the chosen value.</summary>
    internal event Action<bool>? StrangerMessagesChosen;

    /// <summary>True after the "messages from strangers" choice was not saved.</summary>
    [ObservableProperty]
    public partial bool StrangerSaveFailed { get; set; }

    /// <summary>False while the account's value is not known; the switch is disabled then.</summary>
    [ObservableProperty]
    public partial bool IsStrangerMessagesKnown { get; set; }

    /// <summary>Shows the active account's "messages from strangers", without sending it back.</summary>
    internal void ShowStrangerMessages(bool? value, bool saveFailed)
    {
        _isShowingStrangerMessages = true;
        try
        {
            this.IsStrangerMessagesKnown = value.HasValue;
            this.AllowStrangerMessages = value ?? false;
        }
        finally
        {
            _isShowingStrangerMessages = false;
        }

        this.StrangerSaveFailed = saveFailed;
    }

    /// <summary>Raised whenever any user preference changes.</summary>
    public event Action<UserPreferences>? PreferencesChanged;

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>Storage Management section state and commands.</summary>
    public StorageSettingsViewModel Storage { get; }

    /// <summary>Change Password card state and command.</summary>
    public PasswordChangeViewModel Password { get; }

    /// <summary>Application update status and commands.</summary>
    public AppUpdateViewModel Updates { get; }

    /// <summary>True when the Settings dialog overlay is visible.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>True when running on a narrow mobile or compact viewport.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMobileCategoryMenuVisible))]
    [NotifyPropertyChangedFor(nameof(IsSettingsDetailPaneVisible))]
    public partial bool IsCompactLayout { get; set; }

    /// <summary>True on mobile when viewing a specific Settings category detail page.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMobileCategoryMenuVisible))]
    [NotifyPropertyChangedFor(nameof(IsSettingsDetailPaneVisible))]
    public partial bool IsMobileSectionDetailOpen { get; set; }

    /// <summary>True on mobile when the Step 1 full-screen Settings category menu is visible.</summary>
    public bool IsMobileCategoryMenuVisible => this.IsCompactLayout && !this.IsMobileSectionDetailOpen;

    /// <summary>True on desktop or when mobile Step 2 section details are open.</summary>
    public bool IsSettingsDetailPaneVisible => !this.IsCompactLayout || this.IsMobileSectionDetailOpen;

    /// <summary>Currently active Settings sidebar section.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGeneralSection))]
    [NotifyPropertyChangedFor(nameof(IsAccountSection))]
    [NotifyPropertyChangedFor(nameof(IsPrivacySection))]
    [NotifyPropertyChangedFor(nameof(IsSyncSection))]
    [NotifyPropertyChangedFor(nameof(IsStorageSection))]
    [NotifyPropertyChangedFor(nameof(IsThemeSection))]
    [NotifyPropertyChangedFor(nameof(IsNotificationSection))]
    [NotifyPropertyChangedFor(nameof(IsAnnouncementsSection))]
    [NotifyPropertyChangedFor(nameof(IsMessageSection))]
    [NotifyPropertyChangedFor(nameof(IsUtilitiesSection))]
    [NotifyPropertyChangedFor(nameof(IsPerformanceSection))]
    [NotifyPropertyChangedFor(nameof(ActiveSectionTitle))]
    public partial SettingsSection ActiveSection { get; set; } = SettingsSection.General;

    /// <summary>Active signed-in account display name.</summary>
    [ObservableProperty]
    public partial string AccountDisplayName { get; set; } = string.Empty;

    /// <summary>Active signed-in account initials.</summary>
    [ObservableProperty]
    public partial string AccountInitials { get; set; } = "NX";

    /// <summary>Active organization display name.</summary>
    [ObservableProperty]
    public partial string OrganizationName { get; set; } = string.Empty;

    /// <summary>Clean hostname of the connected server.</summary>
    [ObservableProperty]
    public partial string ConnectedServerHost { get; set; } = string.Empty;

    /// <summary>Deterministic avatar color index (<c>0..5</c>) for the active signed-in user.</summary>
    [ObservableProperty]
    public partial int AccountColorIndex { get; set; }

    /// <summary>Selected language index (<c>0</c> = Vietnamese, <c>1</c> = English).</summary>
    [ObservableProperty]
    public partial int SelectedLanguageIndex { get; set; }

    /// <summary>Whether to launch automatically on system startup.</summary>
    [ObservableProperty]
    public partial bool StartOnSystemStartup { get; set; }

    /// <summary>Whether closing the window hides it to the tray.</summary>
    [ObservableProperty]
    public partial bool CloseToTray { get; set; } = true;

    /// <summary>True where the app has a tray icon; set by the head's shell.</summary>
    [ObservableProperty]
    public partial bool HasTray { get; set; }

    /// <summary>
    /// True on a phone, set by the head's shell and never from a width: a narrow desktop window keeps what a desktop
    /// has. A phone shows no start with the system, sound or shortcut settings.
    /// </summary>
    [ObservableProperty]
    public partial bool IsPhone { get; set; }

    /// <summary>Whether to remember the last signed-in account.</summary>
    [ObservableProperty]
    public partial bool RememberLastSignIn { get; set; } = true;

    /// <summary>Whether to lock automatically when idle.</summary>
    [ObservableProperty]
    public partial bool LockOnIdle { get; set; }

    /// <summary>Whether to send typing indicators.</summary>
    [ObservableProperty]
    public partial bool SendTypingIndicator { get; set; } = true;

    /// <summary>Whether non-friend colleagues may send 1-1 direct messages.</summary>
    [ObservableProperty]
    public partial bool AllowStrangerMessages { get; set; }

    /// <summary>Whether to preload media previews on sync.</summary>
    [ObservableProperty]
    public partial bool AutoPreloadMediaOnSync { get; set; } = true;

    /// <summary>Selected theme preference.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLightThemeSelected))]
    [NotifyPropertyChangedFor(nameof(IsDarkThemeSelected))]
    [NotifyPropertyChangedFor(nameof(IsSystemThemeSelected))]
    public partial ThemePreference Theme { get; set; } = ThemePreference.System;

    /// <summary>Whether to apply a subtle conversation tint to the chat background.</summary>
    [ObservableProperty]
    public partial bool UseConversationTintBackground { get; set; }

    /// <summary>Whether desktop/in-app notifications are enabled.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotificationOff))]
    public partial bool EnableNotifications { get; set; } = true;

    /// <summary>Whether a notification of the operating system shows the text of the message.</summary>
    [ObservableProperty]
    public partial bool ShowMessageInNotification { get; set; } = true;

    /// <summary>Whether notification sounds are enabled.</summary>
    [ObservableProperty]
    public partial bool EnableNotificationSound { get; set; } = true;

    /// <summary>When true, Enter sends messages; when false, Ctrl+Enter sends.</summary>
    [ObservableProperty]
    public partial bool SendOnEnter { get; set; } = true;

    /// <summary>Whether drafts are saved and restored across rooms.</summary>
    [ObservableProperty]
    public partial bool AutoRestoreDrafts { get; set; } = true;

    /// <summary>Quick search shortcut Ctrl flag.</summary>
    [ObservableProperty]
    public partial bool QuickSearchCtrl { get; set; } = true;

    /// <summary>Quick search shortcut Alt flag.</summary>
    [ObservableProperty]
    public partial bool QuickSearchAlt { get; set; }

    /// <summary>Quick search shortcut Shift flag.</summary>
    [ObservableProperty]
    public partial bool QuickSearchShift { get; set; }

    /// <summary>Quick search shortcut primary key.</summary>
    [ObservableProperty]
    public partial string QuickSearchKey { get; set; } = "K";

    /// <summary>Capture-with-window shortcut Ctrl flag.</summary>
    [ObservableProperty]
    public partial bool CaptureWindowCtrl { get; set; } = true;

    /// <summary>Capture-with-window shortcut Alt flag.</summary>
    [ObservableProperty]
    public partial bool CaptureWindowAlt { get; set; } = true;

    /// <summary>Capture-with-window shortcut Shift flag.</summary>
    [ObservableProperty]
    public partial bool CaptureWindowShift { get; set; }

    /// <summary>Capture-with-window shortcut primary key.</summary>
    [ObservableProperty]
    public partial string CaptureWindowKey { get; set; } = "S";

    /// <summary>Capture-clean shortcut Ctrl flag.</summary>
    [ObservableProperty]
    public partial bool CaptureCleanCtrl { get; set; } = true;

    /// <summary>Capture-clean shortcut Alt flag.</summary>
    [ObservableProperty]
    public partial bool CaptureCleanAlt { get; set; } = true;

    /// <summary>Capture-clean shortcut Shift flag.</summary>
    [ObservableProperty]
    public partial bool CaptureCleanShift { get; set; }

    /// <summary>Capture-clean shortcut primary key.</summary>
    [ObservableProperty]
    public partial string CaptureCleanKey { get; set; } = "A";

    /// <summary>Whether to display link suggestions from clipboard.</summary>
    [ObservableProperty]
    public partial bool SuggestClipboardLinks { get; set; }

    /// <summary>Whether to show <c>@</c> mention suggestions while typing.</summary>
    [ObservableProperty]
    public partial bool EnableMentionSuggestions { get; set; } = true;

    /// <summary>Whether to show <c>/</c> quick reply suggestions while typing.</summary>
    [ObservableProperty]
    public partial bool EnableQuickReplySuggestions { get; set; } = true;

    /// <summary>Whether to convert common emoticons such as <c>&lt;3</c> and <c>:)</c>.</summary>
    [ObservableProperty]
    public partial bool EnableEmojiShortcuts { get; set; } = true;

    /// <summary>True when General section is selected.</summary>
    public bool IsGeneralSection => this.ActiveSection == SettingsSection.General;

    /// <summary>True when Account &amp; Security section is selected.</summary>
    public bool IsAccountSection => this.ActiveSection == SettingsSection.AccountSecurity;

    /// <summary>True when Privacy section is selected.</summary>
    public bool IsPrivacySection => this.ActiveSection == SettingsSection.Privacy;

    /// <summary>True when Sync section is selected.</summary>
    public bool IsSyncSection => this.ActiveSection == SettingsSection.Sync;

    /// <summary>True when Storage Management section is selected.</summary>
    public bool IsStorageSection => this.ActiveSection == SettingsSection.Storage;

    /// <summary>True when Theme section is selected.</summary>
    public bool IsThemeSection => this.ActiveSection == SettingsSection.Theme;

    /// <summary>True when Notification section is selected.</summary>
    public bool IsNotificationSection => this.ActiveSection == SettingsSection.Notification;

    /// <summary>True when Message section is selected.</summary>
    public bool IsMessageSection => this.ActiveSection == SettingsSection.Message;

    /// <summary>True when Utilities section is selected.</summary>
    public bool IsUtilitiesSection => this.ActiveSection == SettingsSection.Utilities;

    /// <summary>True on the announcements section.</summary>
    public bool IsAnnouncementsSection => this.ActiveSection == SettingsSection.Announcements;

    /// <summary>True on the performance section.</summary>
    public bool IsPerformanceSection => this.ActiveSection == SettingsSection.Performance;

    /// <summary>True when Light theme card is selected.</summary>
    public bool IsLightThemeSelected => this.Theme == ThemePreference.Light;

    /// <summary>True when Dark theme card is selected.</summary>
    public bool IsDarkThemeSelected => this.Theme == ThemePreference.Dark;

    /// <summary>True when System theme card is selected.</summary>
    public bool IsSystemThemeSelected => this.Theme == ThemePreference.System;

    /// <summary>Localized title for <see cref="ActiveSection"/>.</summary>
    public string ActiveSectionTitle => this.ActiveSection switch
    {
        SettingsSection.AccountSecurity => _loc.SettingsNavAccount,
        SettingsSection.Privacy => _loc.SettingsNavPrivacy,
        SettingsSection.Sync => _loc.SettingsNavSync,
        SettingsSection.Storage => _loc.SettingsNavStorage,
        SettingsSection.Theme => _loc.SettingsNavTheme,
        SettingsSection.Notification => _loc.SettingsNavNotification,
        SettingsSection.Message => _loc.SettingsNavMessage,
        SettingsSection.Utilities => _loc.SettingsNavUtilities,
        SettingsSection.Announcements => _loc.SettingsNavAnnouncements,
        SettingsSection.Performance => _loc.SettingsNavPerformance,
        SettingsSection.General or _ => _loc.SettingsNavGeneral,
    };

    /// <summary>True when notifications are turned off.</summary>
    public bool IsNotificationOff => !this.EnableNotifications;

    /// <summary>Localized last synced timestamp string.</summary>
    public string LastSyncedText
    {
        get
        {
            DateTimeOffset timestamp = _lastSyncedAtUtc ?? _time.GetUtcNow();
            string formatted = timestamp.ToLocalTime().ToString("HH:mm - dd/MM/yyyy", CultureInfo.InvariantCulture);
            return _loc.Format("SettingsLastSyncedFormat", formatted);
        }
    }

    // The devices are asked for when their card comes into view, and again for another account while it is in view.
    private DeviceSessionsViewModel? _devicesInView;
    private bool _showsPerformance;

    partial void OnIsOpenChanged(bool value) => this.TrackDevicesInView();

    partial void OnActiveSectionChanged(SettingsSection value) => this.TrackDevicesInView();

    partial void OnIsCompactLayoutChanged(bool value) => this.TrackDevicesInView();

    partial void OnIsMobileSectionDetailOpenChanged(bool value)
    {
        if (!value)
        {
            _isOpenedAtSection = false;
        }

        this.TrackDevicesInView();
    }

    partial void OnDeviceSessionsChanged(DeviceSessionsViewModel? value) => this.TrackDevicesInView();

    private void TrackDevicesInView()
    {
        // The numbers of a measurement are those of the moment the page came into view.
        bool showsPerformance = this.IsOpen && this.IsPerformanceSection && this.IsSettingsDetailPaneVisible;
        if (showsPerformance && !_showsPerformance)
        {
            this.Performance?.Refresh();
        }

        _showsPerformance = showsPerformance;
        DeviceSessionsViewModel? inView = this.IsOpen && this.IsAccountSection && this.IsSettingsDetailPaneVisible
            ? this.DeviceSessions
            : null;
        if (ReferenceEquals(inView, _devicesInView))
        {
            return;
        }

        _devicesInView?.Leave();
        _devicesInView = inView;
        if (inView is not null)
        {
            _ = inView.LoadAsync();
        }
    }

    /// <summary>Loads saved preferences from <see cref="IUserPreferencesStore"/> and applies them.</summary>
    public async Task LoadAsync()
    {
        UserPreferences loaded = await _preferencesStore.LoadAsync().ConfigureAwait(true);
        bool changedMeanwhile = _changedBeforeLoad.Count > 0;
        foreach (Func<UserPreferences, UserPreferences> change in _changedBeforeLoad)
        {
            loaded = change(loaded);
        }

        _changedBeforeLoad.Clear();
        _isLoaded = true;
        this.ApplySnapshot(loaded);
        if (changedMeanwhile)
        {
            _ = _preferencesStore.SaveAsync(this.ToPreferences());
        }

        // Written again when it is wanted: the app may have moved since, or an earlier build wrote another kind of entry.
        if (this.StartOnSystemStartup || await _startupService.IsRegisteredAsync().ConfigureAwait(true))
        {
            await _startupService.SetRegisteredAsync(this.StartOnSystemStartup).ConfigureAwait(true);
        }

        await this.Storage.RefreshAsync().ConfigureAwait(true);
    }

    /// <summary>Opens the Settings dialog on <paramref name="section"/>.</summary>
    public void OpenAt(SettingsSection section)
    {
        this.Password.Reset();
        this.ActiveSection = section;
        this.IsMobileSectionDetailOpen = true;
        _isOpenedAtSection = true;
        this.IsOpen = true;
        if (section == SettingsSection.Storage)
        {
            _ = this.Storage.RefreshAsync();
        }
    }

    /// <summary>Selects a Settings sidebar category.</summary>
    [RelayCommand]
    private void SelectSection(SettingsSection section)
    {
        this.ActiveSection = section;
        this.IsMobileSectionDetailOpen = true;
        _isOpenedAtSection = false;
        if (section == SettingsSection.Storage)
        {
            _ = this.Storage.RefreshAsync();
        }
    }

    /// <summary>
    /// Leaves a section of the compact layout: back to where it was opened from. A section opened from outside, as
    /// from the personal page, closes Settings; one chosen in the category menu goes back to the menu.
    /// </summary>
    [RelayCommand]
    private void BackToMobileMenu()
    {
        if (_isOpenedAtSection)
        {
            this.Close();
        }
        else
        {
            this.IsMobileSectionDetailOpen = false;
        }
    }

    /// <summary>Closes Settings and opens the server/account switcher.</summary>
    [RelayCommand]
    private void SwitchAccountFromMobile()
    {
        this.Close();
        _onSwitchAccountRequested?.Invoke();
    }

    /// <summary>Asks whether to sign out of the active server scope; Settings stays until the member says yes.</summary>
    [RelayCommand]
    private void SignOutFromMobile() => _onSignOutRequested?.Invoke();

    /// <summary>Closes the Settings dialog.</summary>
    [RelayCommand]
    public void Close()
    {
        this.Password.Reset();
        this.IsMobileSectionDetailOpen = false;
        this.IsOpen = false;
    }

    /// <summary>Selects Light theme.</summary>
    [RelayCommand]
    private void SelectLightTheme() => this.Theme = ThemePreference.Light;

    /// <summary>Selects Dark theme.</summary>
    [RelayCommand]
    private void SelectDarkTheme() => this.Theme = ThemePreference.Dark;

    /// <summary>Selects System theme.</summary>
    [RelayCommand]
    private void SelectSystemTheme() => this.Theme = ThemePreference.System;

    /// <summary>Turns notifications on.</summary>
    [RelayCommand]
    private void TurnNotificationsOn() => this.EnableNotifications = true;

    /// <summary>Turns notifications off.</summary>
    [RelayCommand]
    private void TurnNotificationsOff() => this.EnableNotifications = false;

    /// <summary>Triggers a manual conversation sync.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task SyncNowAsync()
    {
        await _onSyncNowRequested().ConfigureAwait(true);
        _lastSyncedAtUtc = _time.GetUtcNow();
        this.OnPropertyChanged(nameof(this.LastSyncedText));
    }

    /// <summary>Locks the active workspace immediately.</summary>
    [RelayCommand]
    private void LockNow() => _onLockNowRequested?.Invoke();

    /// <summary>Triggers a sample notification banner and sound preview when notifications are enabled.</summary>
    [RelayCommand]
    private void TestNotification() => _onTestNotificationRequested?.Invoke();

    /// <summary>The scope key of the account shown last, as stored; empty when none.</summary>
    public async Task<string> ReadShownAccountAsync()
    {
        UserPreferences stored = await _preferencesStore.LoadAsync().ConfigureAwait(false);
        return stored.LastShownScopeKey ?? string.Empty;
    }

    /// <summary>Stores <paramref name="scopeKey"/> as the account shown last.</summary>
    public void RememberShownAccount(string scopeKey) => this.StoreShownAccount(scopeKey);

    /// <summary>Removes <paramref name="scopeKey"/> when it is stored as the account shown last.</summary>
    public void ForgetShownAccount(string scopeKey)
    {
        if (!_isLoaded)
        {
            _changedBeforeLoad.Add(p => string.Equals(p.LastShownScopeKey, scopeKey, StringComparison.Ordinal)
                ? p with { LastShownScopeKey = string.Empty }
                : p);
        }

        if (string.Equals(_lastShownScopeKey, scopeKey, StringComparison.Ordinal))
        {
            this.StoreShownAccount(string.Empty);
        }
    }

    // Board or list in the customers section, for each account that chose.
    private Dictionary<string, bool> _customerBoardChoices = [];

    // The accounts whose customers section shows all customers.
    private Dictionary<string, bool> _customerBookChoices = [];

    // The pipeline of each account, and the accounts whose list shows that one alone.
    private Dictionary<string, Guid> _customerPipelineChoices = [];
    private Dictionary<string, bool> _customerListOnePipelineChoices = [];

    /// <summary>Keeps what an account chose in the customers section: the board, the list, or all customers for none.</summary>
    internal void RememberCustomerView(string scopeKey, bool? board)
    {
        if (board is { } shown)
        {
            _customerBoardChoices[scopeKey] = shown;
            _ = _customerBookChoices.Remove(scopeKey);
            this.NotifyAndSave(p => p with
            {
                CustomerBoardChoices = With(p.CustomerBoardChoices, scopeKey, shown),
                CustomerBookChoices = Without(p.CustomerBookChoices, scopeKey),
            });
        }
        else
        {
            _customerBookChoices[scopeKey] = true;
            this.NotifyAndSave(p => p with { CustomerBookChoices = With(p.CustomerBookChoices, scopeKey, true) });
        }
    }

    /// <summary>Keeps the pipeline an account looks at, and whether its list shows that one alone.</summary>
    internal void RememberCustomerPipeline(string scopeKey, Guid pipelineId, bool onePipelineList)
    {
        if (pipelineId == Guid.Empty)
        {
            _ = _customerPipelineChoices.Remove(scopeKey);
        }
        else
        {
            _customerPipelineChoices[scopeKey] = pipelineId;
        }

        if (onePipelineList)
        {
            _customerListOnePipelineChoices[scopeKey] = true;
        }
        else
        {
            _ = _customerListOnePipelineChoices.Remove(scopeKey);
        }

        this.NotifyAndSave(p => p with
        {
            CustomerPipelineChoices = pipelineId == Guid.Empty
                ? Without(p.CustomerPipelineChoices, scopeKey)
                : With(p.CustomerPipelineChoices, scopeKey, pipelineId),
            CustomerListOnePipelineChoices = onePipelineList
                ? With(p.CustomerListOnePipelineChoices, scopeKey, true)
                : Without(p.CustomerListOnePipelineChoices, scopeKey),
        });
    }

    /// <summary>Removes that choice, when the member is no longer signed in.</summary>
    internal void ForgetCustomerView(string scopeKey)
    {
        // Before the load the choices are in the file only, so the removal is kept whether or not one is shown here.
        if (_customerBoardChoices.Remove(scopeKey) | _customerBookChoices.Remove(scopeKey)
            | _customerPipelineChoices.Remove(scopeKey) | _customerListOnePipelineChoices.Remove(scopeKey)
            | !_isLoaded)
        {
            this.NotifyAndSave(p => p with
            {
                CustomerBoardChoices = Without(p.CustomerBoardChoices, scopeKey),
                CustomerBookChoices = Without(p.CustomerBookChoices, scopeKey),
                CustomerPipelineChoices = Without(p.CustomerPipelineChoices, scopeKey),
                CustomerListOnePipelineChoices = Without(p.CustomerListOnePipelineChoices, scopeKey),
            });
        }
    }

    /// <summary>Returns <see langword="true"/> the first time ever, when the member is to be told that the app keeps running.</summary>
    internal bool TakeKeepsRunningHint()
    {
        if (_knowsItKeepsRunning)
        {
            return false;
        }

        _knowsItKeepsRunning = true;
        this.Save(static p => p with { KnowsItKeepsRunning = true });
        return true;
    }

    // Saved without telling anyone: nothing on screen follows this value.
    private void StoreShownAccount(string scopeKey)
    {
        if (!string.Equals(_lastShownScopeKey, scopeKey, StringComparison.Ordinal))
        {
            _lastShownScopeKey = scopeKey;
            this.Save(p => p with { LastShownScopeKey = scopeKey });
        }
    }

    /// <summary>Records the most recent sign-in host, organization, and email when remembered sign-in is enabled.</summary>
    public void RecordLastSignIn(string serverHost, string organizationSlug, string email)
    {
        bool remember = this.RememberLastSignIn;
        string host = remember ? (serverHost ?? string.Empty).Trim() : string.Empty;
        string slug = remember ? (organizationSlug ?? string.Empty).Trim() : string.Empty;
        string address = remember ? (email ?? string.Empty).Trim() : string.Empty;
        _lastServerHost = host;
        _lastOrganizationSlug = slug;
        _lastEmail = address;

        // The file may say not to remember when the screen, not loaded yet, still says to.
        this.NotifyAndSave(p => p.RememberLastSignIn
            ? p with { LastServerHost = host, LastOrganizationSlug = slug, LastEmail = address }
            : p with { LastServerHost = string.Empty, LastOrganizationSlug = string.Empty, LastEmail = string.Empty });
    }

    /// <summary>Updates the active account summary displayed in Account &amp; Security.</summary>
    public void UpdateActiveAccount(
        string displayName,
        string organizationName,
        string initials,
        string serverHost,
        int colorIndex = 0)
    {
        this.AccountDisplayName = displayName;
        this.OrganizationName = organizationName;
        this.AccountInitials = string.IsNullOrWhiteSpace(initials) ? "NX" : initials;
        this.ConnectedServerHost = serverHost;
        this.AccountColorIndex = colorIndex;
        this.Password.Reset();
    }

    /// <summary>Builds a <see cref="UserPreferences"/> snapshot from the current property values.</summary>
    public UserPreferences ToPreferences()
        => new()
        {
            CustomerBoardChoices = new Dictionary<string, bool>(_customerBoardChoices),
            CustomerBookChoices = new Dictionary<string, bool>(_customerBookChoices),
            CustomerPipelineChoices = new Dictionary<string, Guid>(_customerPipelineChoices),
            CustomerListOnePipelineChoices = new Dictionary<string, bool>(_customerListOnePipelineChoices),
            Locale = this.SelectedLanguageIndex == 1 ? AppLocale.English : AppLocale.Vietnamese,
            StartsWithSystem = this.StartOnSystemStartup,
            QuitsOnClose = !this.CloseToTray,
            KnowsItKeepsRunning = _knowsItKeepsRunning,
            RememberLastSignIn = this.RememberLastSignIn,
            LockOnIdle = this.LockOnIdle,
            SendTypingIndicator = this.SendTypingIndicator,
            AutoPreloadMediaOnSync = this.AutoPreloadMediaOnSync,
            Theme = this.Theme,
            UseConversationTintBackground = this.UseConversationTintBackground,
            EnableNotifications = this.EnableNotifications,
            HideMessageInNotification = !this.ShowMessageInNotification,
            EnableNotificationSound = this.EnableNotificationSound,
            SendOnEnter = this.SendOnEnter,
            AutoRestoreDrafts = this.AutoRestoreDrafts,
            QuickSearchCtrl = this.QuickSearchCtrl,
            QuickSearchAlt = this.QuickSearchAlt,
            QuickSearchShift = this.QuickSearchShift,
            QuickSearchKey = string.IsNullOrWhiteSpace(this.QuickSearchKey) ? "K" : this.QuickSearchKey.Trim().ToUpperInvariant()[..1],
            CaptureWindowCtrl = this.CaptureWindowCtrl,
            CaptureWindowAlt = this.CaptureWindowAlt,
            CaptureWindowShift = this.CaptureWindowShift,
            CaptureWindowKey = string.IsNullOrWhiteSpace(this.CaptureWindowKey) ? "S" : this.CaptureWindowKey.Trim().ToUpperInvariant()[..1],
            CaptureCleanCtrl = this.CaptureCleanCtrl,
            CaptureCleanAlt = this.CaptureCleanAlt,
            CaptureCleanShift = this.CaptureCleanShift,
            CaptureCleanKey = string.IsNullOrWhiteSpace(this.CaptureCleanKey) ? "A" : this.CaptureCleanKey.Trim().ToUpperInvariant()[..1],
            SuggestClipboardLinks = this.SuggestClipboardLinks,
            EnableMentionSuggestions = this.EnableMentionSuggestions,
            EnableQuickReplySuggestions = this.EnableQuickReplySuggestions,
            EnableEmojiShortcuts = this.EnableEmojiShortcuts,
            LastServerHost = this.RememberLastSignIn ? _lastServerHost : string.Empty,
            LastOrganizationSlug = this.RememberLastSignIn ? _lastOrganizationSlug : string.Empty,
            LastEmail = this.RememberLastSignIn ? _lastEmail : string.Empty,
            LastShownScopeKey = _lastShownScopeKey,
        };

    internal void SyncThemeFromShell(ThemePreference theme)
    {
        if (this.Theme == theme)
        {
            return;
        }

        this.Theme = theme;
    }

    private void ApplySnapshot(UserPreferences prefs)
    {
        _isApplyingSnapshot = true;
        try
        {
            _loc.Locale = prefs.Locale;
            this.SelectedLanguageIndex = prefs.Locale == AppLocale.English ? 1 : 0;
            this.StartOnSystemStartup = prefs.StartsWithSystem ?? _startupService.IsOnByDefault;
            this.CloseToTray = !prefs.QuitsOnClose;
            _knowsItKeepsRunning = prefs.KnowsItKeepsRunning;
            this.RememberLastSignIn = prefs.RememberLastSignIn;
            this.LockOnIdle = prefs.LockOnIdle;
            this.SendTypingIndicator = prefs.SendTypingIndicator;
            this.AutoPreloadMediaOnSync = prefs.AutoPreloadMediaOnSync;
            this.Theme = prefs.Theme;
            this.UseConversationTintBackground = prefs.UseConversationTintBackground;
            this.EnableNotifications = prefs.EnableNotifications;
            this.ShowMessageInNotification = !prefs.HideMessageInNotification;
            this.EnableNotificationSound = prefs.EnableNotificationSound;
            this.SendOnEnter = prefs.SendOnEnter;
            this.AutoRestoreDrafts = prefs.AutoRestoreDrafts;
            this.QuickSearchCtrl = prefs.QuickSearchCtrl;
            this.QuickSearchAlt = prefs.QuickSearchAlt;
            this.QuickSearchShift = prefs.QuickSearchShift;
            this.QuickSearchKey = prefs.QuickSearchKey;
            this.CaptureWindowCtrl = prefs.CaptureWindowCtrl;
            this.CaptureWindowAlt = prefs.CaptureWindowAlt;
            this.CaptureWindowShift = prefs.CaptureWindowShift;
            this.CaptureWindowKey = prefs.CaptureWindowKey;
            this.CaptureCleanCtrl = prefs.CaptureCleanCtrl;
            this.CaptureCleanAlt = prefs.CaptureCleanAlt;
            this.CaptureCleanShift = prefs.CaptureCleanShift;
            this.CaptureCleanKey = prefs.CaptureCleanKey;
            this.SuggestClipboardLinks = prefs.SuggestClipboardLinks;
            this.EnableMentionSuggestions = prefs.EnableMentionSuggestions;
            this.EnableQuickReplySuggestions = prefs.EnableQuickReplySuggestions;
            this.EnableEmojiShortcuts = prefs.EnableEmojiShortcuts;
            _lastServerHost = prefs.RememberLastSignIn ? prefs.LastServerHost : string.Empty;
            _lastOrganizationSlug = prefs.RememberLastSignIn ? prefs.LastOrganizationSlug : string.Empty;
            _lastEmail = prefs.RememberLastSignIn ? prefs.LastEmail : string.Empty;
            _lastShownScopeKey = prefs.LastShownScopeKey ?? string.Empty;
            _customerBoardChoices = new Dictionary<string, bool>(prefs.CustomerBoardChoices);
            _customerBookChoices = new Dictionary<string, bool>(prefs.CustomerBookChoices);
            _customerPipelineChoices = new Dictionary<string, Guid>(prefs.CustomerPipelineChoices);
            _customerListOnePipelineChoices = new Dictionary<string, bool>(prefs.CustomerListOnePipelineChoices);
        }
        finally
        {
            _isApplyingSnapshot = false;
        }

        this.PreferencesChanged?.Invoke(prefs);
    }

    internal void Detach() => _loc.LocaleChanged -= this.OnLocaleChanged;

    private void OnLocaleChanged()
    {
        int expected = _loc.Locale == AppLocale.English ? 1 : 0;
        if (this.SelectedLanguageIndex != expected)
        {
            if (!_isLoaded && !_isApplyingSnapshot)
            {
                AppLocale chosen = _loc.Locale;
                _changedBeforeLoad.Add(p => p with { Locale = chosen });
            }

            // Restored, not cleared: a load that changes the language is still applying the rest.
            bool applying = _isApplyingSnapshot;
            _isApplyingSnapshot = true;
            this.SelectedLanguageIndex = expected;
            _isApplyingSnapshot = applying;
        }

        this.OnPropertyChanged(nameof(this.LastSyncedText));
        this.OnPropertyChanged(nameof(this.ActiveSectionTitle));
        this.Storage.ReapplyLocalizedText();
    }

    partial void OnSelectedLanguageIndexChanged(int value)
    {
        if (_isApplyingSnapshot)
        {
            return;
        }

        AppLocale target = value == 1 ? AppLocale.English : AppLocale.Vietnamese;
        _loc.Locale = target;
        this.NotifyAndSave(p => p with { Locale = target });
    }

    partial void OnCloseToTrayChanged(bool value) => this.NotifyAndSave(p => p with { QuitsOnClose = !value });

    partial void OnStartOnSystemStartupChanged(bool value)
    {
        if (!_isApplyingSnapshot)
        {
            _ = _startupService.SetRegisteredAsync(value);
        }

        this.NotifyAndSave(p => p with { StartsWithSystem = value });
    }

    partial void OnRememberLastSignInChanged(bool value)
    {
        if (!value && !_isApplyingSnapshot)
        {
            _lastServerHost = string.Empty;
            _lastOrganizationSlug = string.Empty;
            _lastEmail = string.Empty;
        }

        this.NotifyAndSave(p => value
            ? p with { RememberLastSignIn = true }
            : p with { RememberLastSignIn = false, LastServerHost = string.Empty, LastOrganizationSlug = string.Empty, LastEmail = string.Empty });
    }

    partial void OnLockOnIdleChanged(bool value) => this.NotifyAndSave(p => p with { LockOnIdle = value });
    partial void OnSendTypingIndicatorChanged(bool value) => this.NotifyAndSave(p => p with { SendTypingIndicator = value });
    partial void OnAllowStrangerMessagesChanged(bool value)
    {
        if (_isShowingStrangerMessages)
        {
            return;
        }

        this.StrangerSaveFailed = false;
        this.StrangerMessagesChosen?.Invoke(value);
    }
    partial void OnAutoPreloadMediaOnSyncChanged(bool value) => this.NotifyAndSave(p => p with { AutoPreloadMediaOnSync = value });
    partial void OnThemeChanged(ThemePreference value) => this.NotifyAndSave(p => p with { Theme = value });
    partial void OnUseConversationTintBackgroundChanged(bool value) => this.NotifyAndSave(p => p with { UseConversationTintBackground = value });
    partial void OnEnableNotificationsChanged(bool value) => this.NotifyAndSave(p => p with { EnableNotifications = value });
    partial void OnShowMessageInNotificationChanged(bool value) => this.NotifyAndSave(p => p with { HideMessageInNotification = !value });

    partial void OnEnableNotificationSoundChanged(bool value) => this.NotifyAndSave(p => p with { EnableNotificationSound = value });
    partial void OnSendOnEnterChanged(bool value) => this.NotifyAndSave(p => p with { SendOnEnter = value });
    partial void OnAutoRestoreDraftsChanged(bool value) => this.NotifyAndSave(p => p with { AutoRestoreDrafts = value });
    partial void OnQuickSearchCtrlChanged(bool value) => this.NotifyAndSave(p => p with { QuickSearchCtrl = value });
    partial void OnQuickSearchAltChanged(bool value) => this.NotifyAndSave(p => p with { QuickSearchAlt = value });
    partial void OnQuickSearchShiftChanged(bool value) => this.NotifyAndSave(p => p with { QuickSearchShift = value });
    partial void OnQuickSearchKeyChanged(string value) => this.NotifyAndSave(p => p with { QuickSearchKey = value });
    partial void OnCaptureWindowCtrlChanged(bool value) => this.NotifyAndSave(p => p with { CaptureWindowCtrl = value });
    partial void OnCaptureWindowAltChanged(bool value) => this.NotifyAndSave(p => p with { CaptureWindowAlt = value });
    partial void OnCaptureWindowShiftChanged(bool value) => this.NotifyAndSave(p => p with { CaptureWindowShift = value });
    partial void OnCaptureWindowKeyChanged(string value) => this.NotifyAndSave(p => p with { CaptureWindowKey = value });
    partial void OnCaptureCleanCtrlChanged(bool value) => this.NotifyAndSave(p => p with { CaptureCleanCtrl = value });
    partial void OnCaptureCleanAltChanged(bool value) => this.NotifyAndSave(p => p with { CaptureCleanAlt = value });
    partial void OnCaptureCleanShiftChanged(bool value) => this.NotifyAndSave(p => p with { CaptureCleanShift = value });
    partial void OnCaptureCleanKeyChanged(string value) => this.NotifyAndSave(p => p with { CaptureCleanKey = value });
    partial void OnSuggestClipboardLinksChanged(bool value) => this.NotifyAndSave(p => p with { SuggestClipboardLinks = value });
    partial void OnEnableMentionSuggestionsChanged(bool value) => this.NotifyAndSave(p => p with { EnableMentionSuggestions = value });
    partial void OnEnableQuickReplySuggestionsChanged(bool value) => this.NotifyAndSave(p => p with { EnableQuickReplySuggestions = value });
    partial void OnEnableEmojiShortcutsChanged(bool value) => this.NotifyAndSave(p => p with { EnableEmojiShortcuts = value });

    // The change is what this call did to the preferences, told again for the case that they are not loaded yet.
    private void NotifyAndSave(Func<UserPreferences, UserPreferences> change)
    {
        if (_isApplyingSnapshot)
        {
            return;
        }

        this.PreferencesChanged?.Invoke(this.ToPreferences());
        this.Save(change);
    }

    private void Save(Func<UserPreferences, UserPreferences> change)
    {
        if (_isLoaded)
        {
            _ = _preferencesStore.SaveAsync(this.ToPreferences());
        }
        else
        {
            _changedBeforeLoad.Add(change);
        }
    }

    private static Dictionary<string, T> With<T>(IReadOnlyDictionary<string, T> choices, string scopeKey, T choice)
        => new(choices) { [scopeKey] = choice };

    private static Dictionary<string, T> Without<T>(IReadOnlyDictionary<string, T> choices, string scopeKey)
    {
        Dictionary<string, T> rest = new(choices);
        _ = rest.Remove(scopeKey);
        return rest;
    }
}
