// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;

namespace Nx.UI.ViewModels.Settings;

/// <summary>
/// ViewModel for the Storage Management section of the Settings modal: local usage measurement,
/// cache clearing and locale-aware formatting of the last measured snapshot.
/// </summary>
public sealed partial class SettingsStorageViewModel : ObservableObject
{
    private readonly LocalizationService _loc;
    private readonly IStorageUsageService _storageService;
    private readonly Func<int> _getOtherAccountCount;
    private StorageUsageSnapshot? _lastStorageSnapshot;

    /// <summary>Initializes a new <see cref="SettingsStorageViewModel"/>.</summary>
    public SettingsStorageViewModel(
        LocalizationService localization,
        IStorageUsageService storageService,
        Func<int> getOtherAccountCount)
    {
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(storageService);
        ArgumentNullException.ThrowIfNull(getOtherAccountCount);

        _loc = localization;
        _storageService = storageService;
        _getOtherAccountCount = getOtherAccountCount;
    }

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

        (double appWidth, double otherWidth, double freeWidth) = StorageBarLayoutCalculator.Compute(snapshot);

        this.AppBarWidth = appWidth;
        this.OtherAppsBarWidth = otherWidth;
        this.FreeBarWidth = freeWidth;
    }
}
