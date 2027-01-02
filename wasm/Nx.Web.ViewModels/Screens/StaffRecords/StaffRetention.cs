// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Identity.Abstractions;

namespace Nx.Web.ViewModels.Screens.StaffRecords;

/// <summary>The retention term of the organization and the dialog that changes it.</summary>
public sealed class StaffRetention
{
    private readonly Func<IStaffRecordSocketClient?> _client;
    private readonly Func<string, bool> _can;
    private readonly Func<bool> _isAdmin;
    private readonly Action? _written;
    private int _generation;

    /// <summary>Initializes with nothing read.</summary>
    public StaffRetention(Func<IStaffRecordSocketClient?> client, Func<string, bool> can, Func<bool> isAdmin, Action? written = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(can);
        ArgumentNullException.ThrowIfNull(isAdmin);
        _client = client;
        _can = can;
        _isAdmin = isAdmin;
        _written = written;
    }

    /// <summary>Raised after any state change.</summary>
    public event Action? Changed;

    /// <summary>Gets the term in months, 0 for none, or null while it was not read.</summary>
    public int? Months { get; private set; }

    /// <summary>Gets a value indicating whether the caller may change the term.</summary>
    public bool CanChange => AdminRights.CanManageStaffRecords(_can) && _isAdmin();

    /// <summary>Gets a value indicating whether the dialog is open.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>Gets or sets what is typed; it starts empty, the portal proposes no number.</summary>
    public string Draft { get; set; } = string.Empty;

    /// <summary>Gets a value indicating whether a change is in flight.</summary>
    public bool IsBusy { get; private set; }

    /// <summary>Gets the localization key of why the last change was refused, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Reads the term.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        IStaffRecordSocketClient? client = _client();
        if (client is null || !AdminRights.CanReadStaffRecords(_can))
        {
            return;
        }

        int generation = _generation;
        try
        {
            (OpStatus status, int months) = await client.GetRetentionAsync(ct).ConfigureAwait(false);
            if (generation == _generation && status == OpStatus.Ok)
            {
                this.Months = months;
                this.Changed?.Invoke();
            }
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            // The line is left out; the list says when the server cannot be reached.
        }
    }

    /// <summary>Opens the dialog; whoever reads records sees the term, its field only who may change it.</summary>
    public void Open()
    {
        if (AdminRights.CanReadStaffRecords(_can) && this.Months is not null)
        {
            this.Draft = string.Empty;
            this.ErrorKey = null;
            this.IsOpen = true;
            this.Changed?.Invoke();
        }
    }

    /// <summary>Closes the dialog.</summary>
    public void Close()
    {
        this.IsOpen = false;
        this.Draft = string.Empty;
        this.ErrorKey = null;
        this.Changed?.Invoke();
    }

    /// <summary>Saves the typed term; 0 takes it away.</summary>
    public async Task SaveAsync(CancellationToken ct = default)
    {
        IStaffRecordSocketClient? client = _client();
        if (client is null || this.IsBusy || !this.IsOpen || !this.CanChange)
        {
            return;
        }

        if (!int.TryParse(this.Draft.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int months)
            || months > StaffLimits.MaxRetentionMonths)
        {
            this.ErrorKey = "Staff_Retention_Error";
            return;
        }

        int generation = _generation;
        this.IsBusy = true;
        this.ErrorKey = null;
        this.Changed?.Invoke();
        try
        {
            OpStatus status = await client.SetRetentionAsync(months, ct).ConfigureAwait(false);
            if (generation != _generation)
            {
                return;
            }

            if (status == OpStatus.Ok)
            {
                this.Months = months;
                this.Close();
            }
            else
            {
                this.ErrorKey = status == OpStatus.Forbidden ? "Staff_Delete_NeedsAdmin" : ScreenErrors.ForStatus(status);
            }
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            if (generation == _generation)
            {
                this.ErrorKey = ScreenErrors.ForException(ex);
            }
        }
        finally
        {
            _written?.Invoke();
            if (generation == _generation)
            {
                this.IsBusy = false;
                this.Changed?.Invoke();
            }
        }
    }

    /// <summary>Closes the dialog for a caller who may no longer read records.</summary>
    public void FollowRights()
    {
        if (!AdminRights.CanReadStaffRecords(_can))
        {
            this.Close();
        }
    }

    /// <summary>Drops everything from memory.</summary>
    public void Clear()
    {
        _generation++;
        this.Months = null;
        this.IsBusy = false;
        this.Close();
    }
}
