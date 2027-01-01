// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Storage;
using Nx.Socket.Storage.Abstractions;
using Nx.Web.ViewModels.Session;
using Nx.Web.ViewModels.Text;

namespace Nx.Web.ViewModels.Screens.Organization;

/// <summary>State of the <c>/storage</c> page: the organization's storage use and its limit.</summary>
public sealed class StorageScreen
{
    private readonly LoadSequence _loads = new();
    private readonly ScreenCommand _command = new();
    private readonly Func<IStorageSocketClient?> _client;
    private readonly Func<string, bool> _can;

    // What the field was filled with and the limit it stands for: the text is rounded, the number is not.
    private string _shownInput = string.Empty;
    private long _storedBytes;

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

    /// <summary>Gets a value indicating whether the administrator changed the limit field.</summary>
    public bool IsLimitEdited => !string.Equals(this.LimitInput, _shownInput, StringComparison.Ordinal);

    /// <summary>Uploads older than the months listed: what keeps their sum from reaching the total.</summary>
    public long EarlierMonthsBytes => this.Usage is { } u ? Remainder(u, u.Months.Sum(static m => m.SizeBytes)) : 0;

    /// <summary>Files of members past the list, and files no member uploaded.</summary>
    public long OtherMembersBytes => this.Usage is { } u ? Remainder(u, u.Members.Sum(static m => m.SizeBytes)) : 0;

    /// <summary>Files that belong to no room, such as customer files, exports and profile pictures.</summary>
    public long NoRoomBytes => this.Usage is { } u
        ? Remainder(u, u.Rooms.Sum(static r => r.SizeBytes) + u.OtherRoomBytes + u.DirectMessageBytes)
        : 0;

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
                _storedBytes = usage.LimitBytes;
                _shownInput = usage.LimitBytes > 0
                    ? (usage.LimitBytes / (double)ByteText.Gigabyte).ToString("0.###", CultureInfo.CurrentCulture)
                    : string.Empty;
                this.LimitInput = _shownInput;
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
        long bytes = _storedBytes;
        if (this.IsLimitEdited && !TryReadLimit(this.LimitInput, out bytes))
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
            _storedBytes = bytes;
            _shownInput = this.LimitInput;
            await this.LoadAsync(ct).ConfigureAwait(false);
        }

        return saved;
    }

    // What waits for deletion is in none of the lists.
    private static long Remainder(StorageUsageSnapshot usage, long listed)
        => Math.Max(0, usage.TotalBytes - usage.WaitingBytes - listed);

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
