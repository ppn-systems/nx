// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Abstractions;
using Nx.Socket.Storage;
using Nx.Web.ViewModels.Session;
using Nx.Web.ViewModels.Text;

namespace Nx.Web.ViewModels.Screens;

/// <summary>State of the <c>/storage</c> page: the organization's storage use and its limit.</summary>
public sealed class StorageScreen
{
    private readonly LoadSequence _loads = new();
    private readonly ScreenCommand _command = new();
    private readonly Func<IStorageSocketClient?> _client;
    private readonly Func<string, bool> _can;

    /// <summary>Initializes the screen.</summary>
    public StorageScreen(Func<IStorageSocketClient?> client, Func<string, bool> can)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(can);
        _client = client;
        _can = can;
    }

    /// <summary>Gets a value indicating whether the limit may be changed.</summary>
    public bool CanManage => _can(AdminPermissions.SettingsManage);

    /// <summary>Gets the last loaded figures, or null.</summary>
    public StorageUsageSnapshot? Usage { get; private set; }

    /// <summary>Gets the use against the limit that applies, or null until loaded.</summary>
    public StorageLevel? Level => this.Usage is { } usage ? StorageLevel.Of(usage) : null;

    /// <summary>The text of the limit field: gigabytes, or empty for no limit.</summary>
    public string LimitInput { get; set; } = string.Empty;

    /// <summary>Gets a value indicating whether the figures are loading.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets a value indicating whether a save is in flight.</summary>
    public bool IsBusy => _command.IsBusy;

    /// <summary>Gets the localization key of the last load error, or null.</summary>
    public string? LoadErrorKey { get; private set; }

    /// <summary>Gets the localization key of the last save error, or null.</summary>
    public string? SaveErrorKey { get; private set; }

    /// <summary>Loads the figures with one request.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        IStorageSocketClient? client = _client();
        if (client is null)
        {
            this.LoadErrorKey = ScreenErrors.Network;
            return;
        }

        await _loads.RunAsync(
            v => this.IsLoading = v,
            k => this.LoadErrorKey = k,
            async ticket =>
            {
                StorageUsageSnapshot usage = await client.GetStorageUsageAsync(ct).ConfigureAwait(false);
                if (!_loads.IsCurrent(ticket))
                {
                    return;
                }

                if (usage.Status != OpStatus.Ok)
                {
                    this.LoadErrorKey = ScreenErrors.ForStatus(usage.Status);
                    return;
                }

                this.Usage = usage;
                this.LimitInput = usage.LimitBytes > 0
                    ? (usage.LimitBytes / (double)ByteText.Gigabyte).ToString("0.###", CultureInfo.CurrentCulture)
                    : string.Empty;
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Saves <see cref="LimitInput"/>. Returns <see langword="true"/> when the server now holds it; the figures are read again.
    /// </summary>
    public async Task<bool> SaveLimitAsync(CancellationToken ct = default)
    {
        if (this.IsBusy || !this.CanManage)
        {
            return false;
        }

        this.SaveErrorKey = null;
        if (!TryReadLimit(this.LimitInput, out long bytes))
        {
            this.SaveErrorKey = "Storage_Error_Number";
            return false;
        }

        if (this.Usage is { CeilingBytes: > 0 } usage && bytes > usage.CeilingBytes)
        {
            this.SaveErrorKey = "Storage_Error_Ceiling";
            return false;
        }

        IStorageSocketClient? client = _client();
        if (client is null)
        {
            this.SaveErrorKey = ScreenErrors.Network;
            return false;
        }

        bool saved = await _command.RunAsync(
            () => client.SetStorageLimitAsync(bytes, ct),
            k => this.SaveErrorKey = k,
            ct).ConfigureAwait(false);
        if (saved)
        {
            await this.LoadAsync(ct).ConfigureAwait(false);
        }

        return saved;
    }

    /// <summary>Reads gigabytes written with a comma or a point; empty is no limit (0). Zero and below are refused.</summary>
    public static bool TryReadLimit(string? text, out long bytes)
    {
        bytes = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        if (!decimal.TryParse(text.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal gigabytes)
            || gigabytes <= 0
            || gigabytes > 1_000_000_000m)
        {
            return false;
        }

        bytes = (long)(gigabytes * ByteText.Gigabyte);
        return bytes > 0;
    }
}
