// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;

namespace Nx.UI.ViewModels.Settings;

/// <summary>
/// Where one account is signed in, and the sign-out of its other devices. Each account has its own, so the rows and
/// ids of one never reach another. Called on the UI thread.
/// </summary>
public sealed partial class DeviceSessionsViewModel : ObservableObject, IDisposable
{
    /// <summary>Pause between two sign-outs of "all other devices"; the server limits the rate.</summary>
    public static readonly TimeSpan RevokeSpacing = TimeSpan.FromMilliseconds(200);

    private readonly IDeviceSessionWorkspaceSession _session;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly CancellationTokenSource _stop = new();
    private readonly CancellationToken _stopToken;

    // A list asked for before a sign-out may still carry the device.
    private readonly HashSet<Guid> _ended = [];
    private long _loads;
    private bool _disposed;

    /// <summary>Initializes the view model; nothing is asked for until <see cref="LoadAsync"/>.</summary>
    public DeviceSessionsViewModel(IDeviceSessionWorkspaceSession session, LocalizationService localization, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(time);

        _session = session;
        _loc = localization;
        _time = time;
        _stopToken = _stop.Token;
        _loc.LocaleChanged += this.OnLocaleChanged;
    }

    /// <summary>Gets the texts of the app.</summary>
    public LocalizationService L => _loc;

    /// <summary>Gets the devices: the one in hand first, then by last activity, newest first.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsSignOutOthers))]
    public partial IReadOnlyList<DeviceSessionRowViewModel> Rows { get; private set; } = [];

    /// <summary>True while the list is asked for.</summary>
    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    /// <summary>True when the list could not be asked for.</summary>
    [ObservableProperty]
    public partial bool HasLoadError { get; private set; }

    /// <summary>True while a sign-out is running.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsBusy { get; private set; }

    /// <summary>True while the card asks whether to sign all other devices out.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsSignOutOthers))]
    public partial bool IsConfirmingOthers { get; private set; }

    /// <summary>Gets a value indicating whether no sign-out is running.</summary>
    public bool IsIdle => !this.IsBusy;

    /// <summary>Gets a value indicating whether there is another device to sign out.</summary>
    public bool ShowsSignOutOthers => !this.IsConfirmingOthers && this.Rows.Any(static r => !r.IsCurrent);

    /// <summary>Asks for the list; the answer to the latest request is the one shown.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task LoadAsync()
    {
        if (_disposed)
        {
            return;
        }

        long ticket = ++_loads;
        this.IsLoading = true;
        this.HasLoadError = false;
        OpStatus status;
        IReadOnlyList<DeviceSessionItem> sessions;
        try
        {
            (status, sessions) = await _session.ListOwnDeviceSessionsAsync(_stopToken).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (_stopToken.IsCancellationRequested)
        {
            return;
        }

        if (_disposed || ticket != _loads)
        {
            return;
        }

        this.IsLoading = false;
        this.HasLoadError = status != OpStatus.Ok;
        if (status == OpStatus.Ok)
        {
            this.Show(sessions);
        }
    }

    /// <summary>Drops the open questions and failure notes, when the card goes out of view.</summary>
    internal void Leave()
    {
        this.IsConfirmingOthers = false;
        foreach (DeviceSessionRowViewModel row in this.Rows)
        {
            row.IsConfirming = false;
            row.HasError = false;
        }
    }

    // One question at a time.
    internal void Ask(DeviceSessionRowViewModel row)
    {
        if (this.IsBusy || row.IsCurrent)
        {
            return;
        }

        this.Leave();
        row.IsConfirming = true;
    }

    internal async Task SignOutAsync(DeviceSessionRowViewModel row)
    {
        if (this.IsBusy || row.IsCurrent || !row.IsConfirming)
        {
            return;
        }

        row.IsConfirming = false;
        this.SetBusy(true);
        try
        {
            await this.RevokeAsync(row).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (_stopToken.IsCancellationRequested)
        {
        }
        finally
        {
            this.SetBusy(false);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _stop.Cancel();
        _stop.Dispose();
        _loc.LocaleChanged -= this.OnLocaleChanged;
    }

    [RelayCommand]
    private void AskOthers()
    {
        if (this.IsBusy)
        {
            return;
        }

        this.Leave();
        this.IsConfirmingOthers = true;
    }

    [RelayCommand]
    private void CancelOthers() => this.IsConfirmingOthers = false;

    [RelayCommand]
    private async Task SignOutOthersAsync()
    {
        if (this.IsBusy || !this.IsConfirmingOthers)
        {
            return;
        }

        this.IsConfirmingOthers = false;
        DeviceSessionRowViewModel[] others = [.. this.Rows.Where(static r => !r.IsCurrent)];
        this.SetBusy(true);
        try
        {
            for (int i = 0; i < others.Length; i++)
            {
                if (i > 0)
                {
                    await Task.Delay(RevokeSpacing, _time, _stopToken).ConfigureAwait(true);
                }

                // A list that arrived during the pause may say that this is the device in hand.
                if (others[i].IsCurrent)
                {
                    continue;
                }

                await this.RevokeAsync(others[i]).ConfigureAwait(true);
            }
        }
        catch (OperationCanceledException) when (_stopToken.IsCancellationRequested)
        {
            return;
        }
        finally
        {
            this.SetBusy(false);
        }

        await this.LoadAsync().ConfigureAwait(true);
    }

    private async Task RevokeAsync(DeviceSessionRowViewModel row)
    {
        Guid id = row.Item.DeviceSessionId;
        OpStatus status = await _session.RevokeOwnDeviceSessionAsync(id, _stopToken).ConfigureAwait(true);
        if (_disposed)
        {
            return;
        }

        // A device the server no longer knows is signed out already.
        if (status is OpStatus.Ok or OpStatus.NotFound)
        {
            _ = _ended.Add(id);
            this.Rows = [.. this.Rows.Where(r => r.Item.DeviceSessionId != id)];
        }
        else
        {
            row.HasError = true;
        }
    }

    // Rows are kept by id, so an open question or a failure note survives a new list.
    private void Show(IReadOnlyList<DeviceSessionItem> sessions)
    {
        Dictionary<Guid, DeviceSessionRowViewModel> kept = this.Rows.ToDictionary(static r => r.Item.DeviceSessionId);
        List<DeviceSessionRowViewModel> rows = new(sessions.Count);
        foreach (DeviceSessionItem item in sessions
            .Where(s => !_ended.Contains(s.DeviceSessionId))
            .OrderByDescending(static s => s.IsCurrent)
            .ThenByDescending(static s => s.LastSeenAt))
        {
            if (kept.TryGetValue(item.DeviceSessionId, out DeviceSessionRowViewModel? row))
            {
                row.Show(item);
            }
            else
            {
                row = new DeviceSessionRowViewModel(this, _time, item);
            }

            rows.Add(row);
        }

        this.Rows = rows;
    }

    private void SetBusy(bool busy)
    {
        this.IsBusy = busy;
        this.RefreshRows();
    }

    private void RefreshRows()
    {
        foreach (DeviceSessionRowViewModel row in this.Rows)
        {
            row.Refresh();
        }
    }

    private void OnLocaleChanged() => this.RefreshRows();
}
