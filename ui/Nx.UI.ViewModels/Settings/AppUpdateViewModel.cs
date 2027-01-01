// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Updates;
using Nx.UI.Core.Updates.Abstractions;

namespace Nx.UI.ViewModels.Settings;

/// <summary>ViewModel exposing release update state, progress, and actions to Settings and the shell banner.</summary>
public sealed partial class AppUpdateViewModel : ObservableObject, IDisposable
{
    /// <summary>Interval for periodic background update checks while the app remains open.</summary>
    public static readonly TimeSpan PeriodicCheckInterval = TimeSpan.FromHours(4);

    private readonly LocalizationService _loc;
    private readonly IAppUpdateService _updateService;
    private readonly IUIDispatcher? _dispatcher;
    private readonly TimeProvider _time;
    private readonly ITimer? _checkTimer;
    private DateTimeOffset _lastCheckAt;
    private string? _dismissedVersion;
    private bool _disposed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentVersionLabel))]
    [NotifyPropertyChangedFor(nameof(StatusMessage))]
    [NotifyPropertyChangedFor(nameof(BannerMessage))]
    [NotifyPropertyChangedFor(nameof(IsCheckVisible))]
    [NotifyPropertyChangedFor(nameof(IsDownloadVisible))]
    [NotifyPropertyChangedFor(nameof(IsDownloading))]
    [NotifyPropertyChangedFor(nameof(IsRestartVisible))]
    [NotifyPropertyChangedFor(nameof(IsBannerVisible))]
    [NotifyPropertyChangedFor(nameof(IsBannerActionVisible))]
    [NotifyPropertyChangedFor(nameof(BannerActionLabel))]
    [NotifyPropertyChangedFor(nameof(HasReleaseNotes))]
    public partial AppUpdateSnapshot Snapshot { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBannerVisible))]
    public partial bool IsBannerDismissed { get; set; }

    /// <summary>Initializes a new <see cref="AppUpdateViewModel"/>.</summary>
    public AppUpdateViewModel(
        LocalizationService localization,
        IAppUpdateService? updateService = null,
        IUIDispatcher? dispatcher = null,
        TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(localization);
        _loc = localization;
        _updateService = updateService ?? NullAppUpdateService.Instance;
        _dispatcher = dispatcher;
        this.Snapshot = _updateService.Current;

        _updateService.SnapshotChanged += this.OnServiceSnapshotChanged;
        _loc.LocaleChanged += this.OnLocaleChanged;

        _time = time ?? TimeProvider.System;
        _lastCheckAt = _time.GetUtcNow();
        // A platform without in-app updates has nothing to ask.
        if (!ReferenceEquals(_updateService, NullAppUpdateService.Instance))
        {
            _checkTimer = _time.CreateTimer(_ => this.CheckInBackground(), null, PeriodicCheckInterval, PeriodicCheckInterval);
        }
    }

    /// <summary>Localized label showing the installed client version.</summary>
    public string CurrentVersionLabel => string.Format(
        CultureInfo.CurrentCulture,
        _loc.SettingsUpdateCurrentVersionFormat,
        this.Snapshot.CurrentVersion);

    /// <summary>Localized status description for the Settings update card.</summary>
    public string StatusMessage => this.Snapshot.Status switch
    {
        AppUpdateStatus.Checking => _loc.SettingsUpdateChecking,
        AppUpdateStatus.UpToDate => _loc.SettingsUpdateUpToDate,
        AppUpdateStatus.Available => string.Format(
            CultureInfo.CurrentCulture,
            _loc.SettingsUpdateAvailableFormat,
            this.Snapshot.AvailableVersion ?? string.Empty),
        AppUpdateStatus.Downloading => string.Format(
            CultureInfo.CurrentCulture,
            _loc.SettingsUpdateDownloadingFormat,
            (int)Math.Round(this.Snapshot.DownloadProgress * 100d)),
        AppUpdateStatus.ReadyToInstall => _loc.UpdateBannerReady,
        AppUpdateStatus.Failed when this.Snapshot.ErrorMessage is null => _loc.SettingsUpdateCheckFailed,
        AppUpdateStatus.Failed => string.Format(
            CultureInfo.CurrentCulture,
            _loc.SettingsUpdateFailedFormat,
            this.Snapshot.ErrorMessage),
        AppUpdateStatus.Idle => string.Empty,
        _ => string.Empty,
    };

    /// <summary>Text shown in the non-intrusive top shell update banner.</summary>
    public string BannerMessage => this.Snapshot.Status switch
    {
        AppUpdateStatus.ReadyToInstall => _loc.UpdateBannerReady,
        AppUpdateStatus.Available when this.Snapshot.IsMandatory && this.Snapshot.CanAutoInstall => _loc.UpdateBannerMandatory,
        AppUpdateStatus.Available => string.Format(
            CultureInfo.CurrentCulture,
            this.Snapshot.CanAutoInstall ? _loc.UpdateBannerAvailableFormat
                : this.Snapshot.IsMandatory ? _loc.UpdateBannerPhoneMandatoryFormat
                : _loc.UpdateBannerPhoneAvailableFormat,
            this.Snapshot.AvailableVersion ?? string.Empty),
        AppUpdateStatus.Idle or AppUpdateStatus.Checking or AppUpdateStatus.UpToDate or AppUpdateStatus.Downloading or AppUpdateStatus.Failed => string.Empty,
        _ => string.Empty,
    };

    /// <summary>Text of the action button on the shell banner: restart into a downloaded release, else download it.</summary>
    public string BannerActionLabel => this.Snapshot.Status == AppUpdateStatus.ReadyToInstall
        ? _loc.SettingsUpdateRestartButton
        : _loc.SettingsUpdateDownloadButton;

    /// <summary>Where the notes of the offered version can be read, or <see langword="null"/>.</summary>
    public string? ReleaseNotesUrl => this.Snapshot.CanAutoInstall
        && this.Snapshot.Status is AppUpdateStatus.Available or AppUpdateStatus.ReadyToInstall
        ? this.Snapshot.ReleaseNotesUrl
        : null;

    /// <summary>Whether there are notes to open.</summary>
    public bool HasReleaseNotes => !string.IsNullOrWhiteSpace(this.ReleaseNotesUrl);

    /// <summary>Whether the "Check for updates" button is visible: also beside a version the app cannot install itself.</summary>
    public bool IsCheckVisible => this.Snapshot.Status is AppUpdateStatus.Idle or AppUpdateStatus.UpToDate or AppUpdateStatus.Failed
        || (this.Snapshot.Status == AppUpdateStatus.Available && !this.Snapshot.CanAutoInstall);

    /// <summary>Whether the in-app download button is visible (Windows desktop).</summary>
    public bool IsDownloadVisible => this.Snapshot.Status == AppUpdateStatus.Available && this.Snapshot.CanAutoInstall;

    /// <summary>Whether a download is in progress.</summary>
    public bool IsDownloading => this.Snapshot.Status == AppUpdateStatus.Downloading;

    /// <summary>Whether the staged update is verified and ready to install on restart.</summary>
    public bool IsRestartVisible => this.Snapshot.Status == AppUpdateStatus.ReadyToInstall && this.Snapshot.CanAutoInstall;

    /// <summary>Whether the banner has a button that does something with the release.</summary>
    public bool IsBannerActionVisible => this.IsDownloadVisible || this.IsRestartVisible;

    /// <summary>Whether the shell update banner should be displayed.</summary>
    public bool IsBannerVisible =>
        (!this.IsBannerDismissed || this.Snapshot.IsMandatory)
        && (this.Snapshot.Status is AppUpdateStatus.Available or AppUpdateStatus.ReadyToInstall);

    /// <summary>Checks the release channel manifest.</summary>
    [RelayCommand]
    public Task CheckForUpdatesAsync() => _updateService.CheckForUpdatesAsync(userInitiated: true, CancellationToken.None);

    /// <summary>Downloads the update package.</summary>
    [RelayCommand]
    public Task DownloadUpdateAsync() => _updateService.DownloadUpdateAsync(CancellationToken.None);

    /// <summary>Applies the staged update and restarts the client.</summary>
    [RelayCommand]
    public Task<bool> ApplyUpdateAndRestartAsync() => _updateService.ApplyUpdateAndRestartAsync(CancellationToken.None);

    /// <summary>Executes the appropriate primary action from the shell banner.</summary>
    [RelayCommand]
    public Task ExecuteBannerActionAsync()
    {
        return this.Snapshot.Status == AppUpdateStatus.ReadyToInstall
            ? this.ApplyUpdateAndRestartAsync()
            : this.DownloadUpdateAsync();
    }

    /// <summary>Dismisses the non-mandatory shell update banner for the current session.</summary>
    [RelayCommand]
    public void DismissBanner()
    {
        if (!this.Snapshot.IsMandatory)
        {
            _dismissedVersion = this.Snapshot.AvailableVersion;
            this.IsBannerDismissed = true;
        }
    }

    /// <summary>
    /// Called when the app is in front again: checks now when the last check is an interval old, since a sleeping device
    /// runs no timer.
    /// </summary>
    internal void CheckIfDue()
    {
        if (_time.GetUtcNow() - _lastCheckAt >= PeriodicCheckInterval)
        {
            this.CheckInBackground();
        }
    }

    /// <summary>Ends the background checks.</summary>
    public void Dispose()
    {
        _disposed = true;
        _checkTimer?.Dispose();
    }

    private void CheckInBackground()
    {
        if (_disposed || _checkTimer is null)
        {
            return;
        }

        _lastCheckAt = _time.GetUtcNow();
        _ = _updateService.CheckForUpdatesAsync(userInitiated: false, CancellationToken.None);
    }

    private void OnServiceSnapshotChanged(AppUpdateSnapshot snapshot)
    {
        if (_dispatcher is not null)
        {
            _dispatcher.Post(() => this.ApplySnapshot(snapshot));
        }
        else
        {
            this.ApplySnapshot(snapshot);
        }
    }

    private void ApplySnapshot(AppUpdateSnapshot snapshot)
    {
        if (snapshot.IsMandatory
            || snapshot.Status == AppUpdateStatus.ReadyToInstall
            || (snapshot.Status == AppUpdateStatus.Available
                && !string.Equals(snapshot.AvailableVersion, _dismissedVersion, StringComparison.OrdinalIgnoreCase)))
        {
            this.IsBannerDismissed = false;
        }

        this.Snapshot = snapshot;
    }

    private void OnLocaleChanged()
    {
        this.OnPropertyChanged(nameof(this.CurrentVersionLabel));
        this.OnPropertyChanged(nameof(this.StatusMessage));
        this.OnPropertyChanged(nameof(this.BannerMessage));
        this.OnPropertyChanged(nameof(this.BannerActionLabel));
    }
}
