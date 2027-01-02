// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Workspace;

namespace Nx.UI.ViewModels.Settings;

/// <summary>One row of the signed-in devices card.</summary>
public sealed partial class DeviceSessionRowViewModel : ObservableObject
{
    private readonly DeviceSessionsViewModel _owner;
    private readonly TimeProvider _time;

    internal DeviceSessionRowViewModel(DeviceSessionsViewModel owner, TimeProvider time, DeviceSessionItem item)
    {
        _owner = owner;
        _time = time;
        this.Item = item;
    }

    /// <summary>Gets the texts of the app.</summary>
    public LocalizationService L => _owner.L;

    /// <summary>Gets what the server said about this device.</summary>
    public DeviceSessionItem Item { get; private set; }

    /// <summary>Gets the name of the device, or a neutral text when it gave none.</summary>
    public string Name => string.IsNullOrWhiteSpace(this.Item.DeviceName) ? this.L.SettingsDeviceUnnamed : this.Item.DeviceName;

    /// <summary>Gets a value indicating whether this is the device in hand.</summary>
    public bool IsCurrent => this.Item.IsCurrent;

    /// <summary>Gets the day of the sign-in.</summary>
    public string SignedInText => this.L.Format(nameof(LocalizationService.SettingsDeviceSignedInFormat), this.Day(this.Item.SignedInAt));

    /// <summary>Gets the day the device was last active; never a time, the server records it about once a day.</summary>
    public string LastActiveText => this.L.Format(nameof(LocalizationService.SettingsDeviceLastActiveFormat), this.Day(this.Item.LastSeenAt));

    /// <summary>True while the row asks whether to sign the device out.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsSignOut))]
    public partial bool IsConfirming { get; set; }

    /// <summary>True after signing this device out did not work.</summary>
    [ObservableProperty]
    public partial bool HasError { get; set; }

    /// <summary>Gets a value indicating whether the sign-out button is shown; the device in hand has none.</summary>
    public bool ShowsSignOut => !this.IsCurrent && !this.IsConfirming;

    /// <summary>Gets a value indicating whether no other sign-out is running.</summary>
    public bool IsIdle => !_owner.IsBusy;

    internal void Show(DeviceSessionItem item)
    {
        this.Item = item;
        this.Refresh();
    }

    // Every text and flag is computed, from the item, the language and the owner.
    internal void Refresh() => this.OnPropertyChanged(string.Empty);

    [RelayCommand]
    private void Ask() => _owner.Ask(this);

    [RelayCommand]
    private void Cancel() => this.IsConfirming = false;

    [RelayCommand]
    private Task ConfirmAsync() => _owner.SignOutAsync(this);

    private string Day(DateTimeOffset at)
        => TimeZoneInfo.ConvertTime(at, _time.LocalTimeZone).ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);
}
