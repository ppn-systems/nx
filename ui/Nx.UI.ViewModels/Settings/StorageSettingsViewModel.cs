// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Storage;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Core.Text;

namespace Nx.UI.ViewModels.Settings;

/// <summary>
/// ViewModel for the Storage Management section of the Settings dialog: local usage measurement,
/// cache clearing and locale-aware formatting of the last measured snapshot.
/// </summary>
public sealed partial class StorageSettingsViewModel : ObservableObject
{
    private readonly LocalizationService _loc;
    private readonly IStorageUsageService _storageService;
    private LocalStorageUsageSnapshot? _lastStorageSnapshot;

    /// <summary>Initializes a new <see cref="StorageSettingsViewModel"/>.</summary>
    public StorageSettingsViewModel(
        LocalizationService localization,
        IStorageUsageService storageService)
    {
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(storageService);

        _loc = localization;
        _storageService = storageService;
    }

    /// <summary>Formatted total local app storage.</summary>
    [ObservableProperty]
    public partial string AppTotalFormatted { get; set; } = string.Empty;

    /// <summary>Drive display label.</summary>
    [ObservableProperty]
    public partial string DriveLabel { get; set; } = string.Empty;

    /// <summary>Formatted media and files storage size.</summary>
    [ObservableProperty]
    public partial string MediaSizeFormatted { get; set; } = string.Empty;

    /// <summary>True when there is downloaded media to clear.</summary>
    [ObservableProperty]
    public partial bool HasClearableMedia { get; set; }

    /// <summary>True when the drive could be measured; its figures are shown only then.</summary>
    [ObservableProperty]
    public partial bool HasDriveFigures { get; set; }

    /// <summary>Formatted system data storage size.</summary>
    [ObservableProperty]
    public partial string SystemDataSizeFormatted { get; set; } = string.Empty;

    /// <summary>Formatted free space text on host drive.</summary>
    [ObservableProperty]
    public partial string DriveFreeFormatted { get; set; } = string.Empty;

    /// <summary>Formatted storage measurement timestamp text.</summary>
    [ObservableProperty]
    public partial string LastUpdatedText { get; set; } = string.Empty;

    /// <summary>Proportional width for the app storage bar segment.</summary>
    [ObservableProperty]
    public partial double AppBarWidth { get; set; }

    /// <summary>Proportional width for the other-apps storage bar segment.</summary>
    [ObservableProperty]
    public partial double OtherAppsBarWidth { get; set; }

    /// <summary>Proportional width for the free-space bar segment.</summary>
    [ObservableProperty]
    public partial double FreeBarWidth { get; set; }

    /// <summary>Re-measures local storage usage.</summary>
    public Task RefreshAsync() => this.RefreshStorageAsync();

    /// <summary>Re-applies the last measured snapshot so locale-dependent text is re-rendered.</summary>
    internal void ReapplyLocalizedText()
    {
        if (_lastStorageSnapshot is not null)
        {
            this.ApplyStorageSnapshot(_lastStorageSnapshot);
        }
    }

    /// <summary>Re-measures local storage usage.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task RefreshStorageAsync()
    {
        LocalStorageUsageSnapshot snapshot = await _storageService
            .MeasureAsync()
            .ConfigureAwait(true);
        this.ApplyStorageSnapshot(snapshot);
    }

    /// <summary>Clears the downloaded media and measures again.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ClearCacheAsync()
    {
        LocalStorageUsageSnapshot snapshot = await _storageService
            .ClearCacheAsync()
            .ConfigureAwait(true);
        this.ApplyStorageSnapshot(snapshot);
    }

    private void ApplyStorageSnapshot(LocalStorageUsageSnapshot snapshot)
    {
        _lastStorageSnapshot = snapshot;
        this.DriveLabel = snapshot.DriveLabel;
        this.AppTotalFormatted = StorageSizeFormatter.FormatBytes(snapshot.AppTotalBytes);
        this.MediaSizeFormatted = StorageSizeFormatter.FormatBytes(snapshot.MediaBytes);
        this.HasClearableMedia = snapshot.MediaBytes > 0;
        this.HasDriveFigures = snapshot.DriveCapacityBytes > 0;
        this.SystemDataSizeFormatted = StorageSizeFormatter.FormatBytes(snapshot.SystemDataBytes);
        this.DriveFreeFormatted = _loc.Format(nameof(LocalizationService.SettingsStorageFreeFormat), StorageSizeFormatter.FormatBytes(snapshot.DriveFreeBytes));

        string formattedTime = snapshot.MeasuredAtUtc.ToLocalTime().ToString("HH:mm - dd/MM/yyyy", CultureInfo.InvariantCulture);
        this.LastUpdatedText = _loc.Format(nameof(LocalizationService.SettingsStorageUpdatedFormat), formattedTime);

        (double appWidth, double otherWidth, double freeWidth) = StorageBarLayoutCalculator.Compute(snapshot);

        this.AppBarWidth = appWidth;
        this.OtherAppsBarWidth = otherWidth;
        this.FreeBarWidth = freeWidth;
    }
}
