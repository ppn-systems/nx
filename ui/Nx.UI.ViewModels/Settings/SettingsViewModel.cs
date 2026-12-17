// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Globalization;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Text;

namespace Nx.UI.ViewModels.Settings;

/// <summary>
/// ViewModel for the Zalo-style multi-category Settings modal covering General, Account &amp; Security,
/// Privacy, Sync, Storage Management, Theme, Notification, Message, and Utilities.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private const double StorageTrackTotalWidth = 460.0;

    private readonly LocalizationService _loc;
    private readonly IUserPreferencesStore _preferencesStore;
    private readonly IStorageUsageService _storageService;
    private readonly IStartupRegistrationService _startupService;
    private readonly TimeProvider _time;
    private readonly Func<int> _getOtherAccountCount;
    private readonly Action _onAddWorkspaceRequested;
    private readonly Func<Task> _onSignOutRequested;
    private readonly Func<Task> _onSyncNowRequested;
    private readonly Action? _onLockNowRequested;
    private readonly Action? _onTestNotificationRequested;

    private bool _isApplyingSnapshot;
    private StorageUsageSnapshot? _lastStorageSnapshot;
    private DateTimeOffset? _lastSyncedAtUtc;
    private string _lastServerHost = string.Empty;
    private string _lastOrganizationSlug = string.Empty;
    private string _lastEmail = string.Empty;

    /// <summary>Initializes a new <see cref="SettingsViewModel"/>.</summary>
    public SettingsViewModel(
        LocalizationService localization,
        IUserPreferencesStore preferencesStore,
        IStorageUsageService storageService,
        TimeProvider time,
        Func<int> getOtherAccountCount,
        Action onAddWorkspaceRequested,
        Func<Task> onSignOutRequested,
        Func<Task> onSyncNowRequested,
        IStartupRegistrationService? startupService = null,
        Action? onLockNowRequested = null,
        Action? onTestNotificationRequested = null)
    {
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(preferencesStore);
        ArgumentNullException.ThrowIfNull(storageService);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(getOtherAccountCount);
        ArgumentNullException.ThrowIfNull(onAddWorkspaceRequested);
        ArgumentNullException.ThrowIfNull(onSignOutRequested);
        ArgumentNullException.ThrowIfNull(onSyncNowRequested);

        _loc = localization;
        _preferencesStore = preferencesStore;
        _storageService = storageService;
        _startupService = startupService ?? new Nx.UI.Core.Preferences.InMemoryStartupRegistrationService();
        _time = time;
        _getOtherAccountCount = getOtherAccountCount;
        _onAddWorkspaceRequested = onAddWorkspaceRequested;
        _onSignOutRequested = onSignOutRequested;
        _onSyncNowRequested = onSyncNowRequested;
        _onLockNowRequested = onLockNowRequested;
        _onTestNotificationRequested = onTestNotificationRequested;

        _loc.LocaleChanged += this.OnLocaleChanged;
        this.SelectedLanguageIndex = _loc.Locale == AppLocale.Vietnamese ? 0 : 1;
        _lastSyncedAtUtc = _time.GetUtcNow();
    }

    /// <summary>Raised whenever any user preference changes.</summary>
    public event Action<UserPreferences>? PreferencesChanged;

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>True when the Settings modal overlay is visible.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>Currently active Settings sidebar section.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGeneralSection))]
    [NotifyPropertyChangedFor(nameof(IsAccountSection))]
    [NotifyPropertyChangedFor(nameof(IsPrivacySection))]
    [NotifyPropertyChangedFor(nameof(IsSyncSection))]
    [NotifyPropertyChangedFor(nameof(IsStorageSection))]
    [NotifyPropertyChangedFor(nameof(IsThemeSection))]
    [NotifyPropertyChangedFor(nameof(IsNotificationSection))]
    [NotifyPropertyChangedFor(nameof(IsMessageSection))]
    [NotifyPropertyChangedFor(nameof(IsUtilitiesSection))]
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

    /// <summary>Selected language index (<c>0</c> = Vietnamese, <c>1</c> = English).</summary>
    [ObservableProperty]
    public partial int SelectedLanguageIndex { get; set; }

    /// <summary>Whether to launch automatically on system startup.</summary>
    [ObservableProperty]
    public partial bool StartOnSystemStartup { get; set; }

    /// <summary>Whether to remember the last signed-in account.</summary>
    [ObservableProperty]
    public partial bool RememberLastSignIn { get; set; } = true;

    /// <summary>Whether to lock automatically when idle.</summary>
    [ObservableProperty]
    public partial bool LockOnIdle { get; set; }

    /// <summary>Whether to show online presence status.</summary>
    [ObservableProperty]
    public partial bool ShowOnlineStatus { get; set; } = true;

    /// <summary>Whether to send read receipts.</summary>
    [ObservableProperty]
    public partial bool SendReadReceipts { get; set; } = true;

    /// <summary>Whether to send typing indicators.</summary>
    [ObservableProperty]
    public partial bool SendTypingIndicator { get; set; } = true;

    /// <summary>Whether to preload media previews on sync.</summary>
    [ObservableProperty]
    public partial bool AutoPreloadMediaOnSync { get; set; } = true;

    /// <summary>Selected theme preference.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLightThemeSelected))]
    [NotifyPropertyChangedFor(nameof(IsDarkThemeSelected))]
    [NotifyPropertyChangedFor(nameof(IsSystemThemeSelected))]
    public partial ThemePreference Theme { get; set; } = ThemePreference.Dark;

    /// <summary>Whether to apply a subtle conversation tint to the chat background.</summary>
    [ObservableProperty]
    public partial bool UseConversationTintBackground { get; set; }

    /// <summary>Whether desktop/in-app notifications are enabled.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotificationOff))]
    public partial bool EnableNotifications { get; set; } = true;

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

    /// <summary>Formatted total local app storage.</summary>
    [ObservableProperty]
    public partial string AppTotalFormatted { get; set; } = "0 B";

    /// <summary>Drive display label.</summary>
    [ObservableProperty]
    public partial string DriveLabel { get; set; } = "Local Disk";

    /// <summary>Formatted media and files storage size.</summary>
    [ObservableProperty]
    public partial string MediaSizeFormatted { get; set; } = "0 B";

    /// <summary>Formatted temporary cache size.</summary>
    [ObservableProperty]
    public partial string CacheSizeFormatted { get; set; } = "0 B";

    /// <summary>True when cache has bytes that can be cleared.</summary>
    [ObservableProperty]
    public partial bool HasClearableCache { get; set; }

    /// <summary>Formatted system data storage size.</summary>
    [ObservableProperty]
    public partial string SystemDataSizeFormatted { get; set; } = "0 B";

    /// <summary>Formatted other accounts storage size.</summary>
    [ObservableProperty]
    public partial string OtherAccountsSizeFormatted { get; set; } = "0 B";

    /// <summary>Formatted free space text on host drive.</summary>
    [ObservableProperty]
    public partial string DriveFreeFormatted { get; set; } = string.Empty;

    /// <summary>Formatted storage measurement timestamp text.</summary>
    [ObservableProperty]
    public partial string LastUpdatedText { get; set; } = string.Empty;

    /// <summary>Proportional width for the app storage bar segment.</summary>
    [ObservableProperty]
    public partial double AppBarWidth { get; set; } = 12.0;

    /// <summary>Proportional width for the other-apps storage bar segment.</summary>
    [ObservableProperty]
    public partial double OtherAppsBarWidth { get; set; } = 320.0;

    /// <summary>Proportional width for the free-space bar segment.</summary>
    [ObservableProperty]
    public partial double FreeBarWidth { get; set; } = 128.0;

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

    /// <summary>True when Light theme card is selected.</summary>
    public bool IsLightThemeSelected => this.Theme == ThemePreference.Light;

    /// <summary>True when Dark theme card is selected.</summary>
    public bool IsDarkThemeSelected => this.Theme == ThemePreference.Dark;

    /// <summary>True when System theme card is selected.</summary>
    public bool IsSystemThemeSelected => this.Theme == ThemePreference.System;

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

    /// <summary>Loads saved preferences from <see cref="IUserPreferencesStore"/> and applies them.</summary>
    public async Task LoadAsync()
    {
        UserPreferences loaded = await _preferencesStore.LoadAsync().ConfigureAwait(true);
        this.ApplySnapshot(loaded);

        bool currentlyRegistered = await _startupService.IsRegisteredAsync().ConfigureAwait(true);
        if (currentlyRegistered != loaded.StartOnSystemStartup)
        {
            await _startupService.SetRegisteredAsync(loaded.StartOnSystemStartup).ConfigureAwait(true);
        }

        await this.RefreshStorageAsync().ConfigureAwait(true);
    }

    /// <summary>Opens the Settings modal on <paramref name="section"/>.</summary>
    [RelayCommand]
    public void OpenAt(SettingsSection section)
    {
        this.ActiveSection = section;
        this.IsOpen = true;
        if (section == SettingsSection.Storage)
        {
            _ = this.RefreshStorageAsync();
        }
    }

    /// <summary>Selects a Settings sidebar category.</summary>
    [RelayCommand]
    private void SelectSection(SettingsSection section)
    {
        this.ActiveSection = section;
        if (section == SettingsSection.Storage)
        {
            _ = this.RefreshStorageAsync();
        }
    }

    /// <summary>Closes the Settings modal.</summary>
    [RelayCommand]
    public void Close() => this.IsOpen = false;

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

    /// <summary>Re-measures local storage usage.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task RefreshStorageAsync()
    {
        StorageUsageSnapshot snapshot = await _storageService
            .MeasureAsync(_getOtherAccountCount())
            .ConfigureAwait(true);
        this.ApplyStorageSnapshot(snapshot);
    }

    /// <summary>Clears temporary cache and updates storage metrics.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ClearCacheAsync()
    {
        StorageUsageSnapshot snapshot = await _storageService
            .ClearCacheAsync(_getOtherAccountCount())
            .ConfigureAwait(true);
        this.ApplyStorageSnapshot(snapshot);
    }

    /// <summary>Closes Settings and opens the Add Workspace flow.</summary>
    [RelayCommand]
    private void AddWorkspace()
    {
        this.IsOpen = false;
        _onAddWorkspaceRequested();
    }

    /// <summary>Closes Settings and signs out of the active workspace.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task SignOutAsync()
    {
        this.IsOpen = false;
        await _onSignOutRequested().ConfigureAwait(true);
    }

    /// <summary>Locks the active workspace immediately.</summary>
    [RelayCommand]
    private void LockNow() => _onLockNowRequested?.Invoke();

    /// <summary>Triggers a sample notification banner and sound preview when notifications are enabled.</summary>
    [RelayCommand]
    private void TestNotification() => _onTestNotificationRequested?.Invoke();

    /// <summary>Records the most recent sign-in host, organization, and email when remembered sign-in is enabled.</summary>
    public void RecordLastSignIn(string serverHost, string organizationSlug, string email)
    {
        if (!this.RememberLastSignIn)
        {
            _lastServerHost = string.Empty;
            _lastOrganizationSlug = string.Empty;
            _lastEmail = string.Empty;
            this.NotifyAndSave();
            return;
        }

        _lastServerHost = (serverHost ?? string.Empty).Trim();
        _lastOrganizationSlug = (organizationSlug ?? string.Empty).Trim();
        _lastEmail = (email ?? string.Empty).Trim();
        this.NotifyAndSave();
    }

    /// <summary>Updates the active account summary displayed in Account &amp; Security.</summary>
    public void UpdateActiveAccount(string displayName, string organizationName, string initials, string serverHost)
    {
        this.AccountDisplayName = displayName;
        this.OrganizationName = organizationName;
        this.AccountInitials = string.IsNullOrWhiteSpace(initials) ? "NX" : initials;
        this.ConnectedServerHost = serverHost;
    }

    /// <summary>Builds a <see cref="UserPreferences"/> snapshot from the current property values.</summary>
    public UserPreferences ToPreferences()
        => new()
        {
            Locale = this.SelectedLanguageIndex == 1 ? AppLocale.English : AppLocale.Vietnamese,
            StartOnSystemStartup = this.StartOnSystemStartup,
            RememberLastSignIn = this.RememberLastSignIn,
            LockOnIdle = this.LockOnIdle,
            ShowOnlineStatus = this.ShowOnlineStatus,
            SendReadReceipts = this.SendReadReceipts,
            SendTypingIndicator = this.SendTypingIndicator,
            AutoPreloadMediaOnSync = this.AutoPreloadMediaOnSync,
            Theme = this.Theme,
            UseConversationTintBackground = this.UseConversationTintBackground,
            EnableNotifications = this.EnableNotifications,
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
            this.StartOnSystemStartup = prefs.StartOnSystemStartup;
            this.RememberLastSignIn = prefs.RememberLastSignIn;
            this.LockOnIdle = prefs.LockOnIdle;
            this.ShowOnlineStatus = prefs.ShowOnlineStatus;
            this.SendReadReceipts = prefs.SendReadReceipts;
            this.SendTypingIndicator = prefs.SendTypingIndicator;
            this.AutoPreloadMediaOnSync = prefs.AutoPreloadMediaOnSync;
            this.Theme = prefs.Theme;
            this.UseConversationTintBackground = prefs.UseConversationTintBackground;
            this.EnableNotifications = prefs.EnableNotifications;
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
        }
        finally
        {
            _isApplyingSnapshot = false;
        }

        this.PreferencesChanged?.Invoke(prefs);
    }

    private void ApplyStorageSnapshot(StorageUsageSnapshot snapshot)
    {
        _lastStorageSnapshot = snapshot;
        this.DriveLabel = snapshot.DriveLabel;
        this.AppTotalFormatted = StorageSizeFormatter.FormatBytes(snapshot.AppTotalBytes);
        this.MediaSizeFormatted = StorageSizeFormatter.FormatBytes(snapshot.MediaBytes);
        this.CacheSizeFormatted = StorageSizeFormatter.FormatBytes(snapshot.CacheBytes);
        this.HasClearableCache = snapshot.CacheBytes > 0;
        this.SystemDataSizeFormatted = StorageSizeFormatter.FormatBytes(snapshot.SystemDataBytes);
        this.OtherAccountsSizeFormatted = StorageSizeFormatter.FormatBytes(snapshot.OtherAccountsBytes);
        this.DriveFreeFormatted = _loc.Format("SettingsStorageFreeFormat", StorageSizeFormatter.FormatBytes(snapshot.DriveFreeBytes));

        string formattedTime = snapshot.MeasuredAtUtc.ToLocalTime().ToString("HH:mm - dd/MM/yyyy", CultureInfo.InvariantCulture);
        this.LastUpdatedText = _loc.Format("SettingsStorageUpdatedFormat", formattedTime);

        double total = Math.Max(1.0, snapshot.DriveCapacityBytes);
        double appWidth = snapshot.AppTotalBytes > 0
            ? Math.Max(8.0, StorageTrackTotalWidth * (snapshot.AppTotalBytes / total))
            : 0.0;
        double freeWidth = snapshot.DriveFreeBytes > 0
            ? Math.Max(8.0, StorageTrackTotalWidth * (snapshot.DriveFreeBytes / total))
            : 0.0;
        double otherWidth = Math.Max(0.0, StorageTrackTotalWidth - appWidth - freeWidth);

        this.AppBarWidth = appWidth;
        this.OtherAppsBarWidth = otherWidth;
        this.FreeBarWidth = freeWidth;
    }

    private void OnLocaleChanged()
    {
        int expected = _loc.Locale == AppLocale.English ? 1 : 0;
        if (this.SelectedLanguageIndex != expected)
        {
            _isApplyingSnapshot = true;
            this.SelectedLanguageIndex = expected;
            _isApplyingSnapshot = false;
        }

        this.OnPropertyChanged(nameof(this.LastSyncedText));
        if (_lastStorageSnapshot is not null)
        {
            this.ApplyStorageSnapshot(_lastStorageSnapshot);
        }
    }

    private void NotifyAndSave()
    {
        if (_isApplyingSnapshot)
        {
            return;
        }

        UserPreferences snapshot = this.ToPreferences();
        this.PreferencesChanged?.Invoke(snapshot);
        _ = _preferencesStore.SaveAsync(snapshot);
    }

    partial void OnSelectedLanguageIndexChanged(int value)
    {
        if (_isApplyingSnapshot)
        {
            return;
        }

        AppLocale target = value == 1 ? AppLocale.English : AppLocale.Vietnamese;
        _loc.Locale = target;
        this.NotifyAndSave();
    }

    partial void OnStartOnSystemStartupChanged(bool value)
    {
        if (!_isApplyingSnapshot)
        {
            _ = _startupService.SetRegisteredAsync(value);
        }

        this.NotifyAndSave();
    }

    partial void OnRememberLastSignInChanged(bool value)
    {
        if (!value && !_isApplyingSnapshot)
        {
            _lastServerHost = string.Empty;
            _lastOrganizationSlug = string.Empty;
            _lastEmail = string.Empty;
        }

        this.NotifyAndSave();
    }
    partial void OnLockOnIdleChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnShowOnlineStatusChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnSendReadReceiptsChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnSendTypingIndicatorChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnAutoPreloadMediaOnSyncChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnThemeChanged(ThemePreference value) { _ = value; this.NotifyAndSave(); }
    partial void OnUseConversationTintBackgroundChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnEnableNotificationsChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnEnableNotificationSoundChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnSendOnEnterChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnAutoRestoreDraftsChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnQuickSearchCtrlChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnQuickSearchAltChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnQuickSearchShiftChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnQuickSearchKeyChanged(string value) { _ = value; this.NotifyAndSave(); }
    partial void OnCaptureWindowCtrlChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnCaptureWindowAltChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnCaptureWindowShiftChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnCaptureWindowKeyChanged(string value) { _ = value; this.NotifyAndSave(); }
    partial void OnCaptureCleanCtrlChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnCaptureCleanAltChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnCaptureCleanShiftChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnCaptureCleanKeyChanged(string value) { _ = value; this.NotifyAndSave(); }
    partial void OnSuggestClipboardLinksChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnEnableMentionSuggestionsChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnEnableQuickReplySuggestionsChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnEnableEmojiShortcutsChanged(bool value) { _ = value; this.NotifyAndSave(); }
}
