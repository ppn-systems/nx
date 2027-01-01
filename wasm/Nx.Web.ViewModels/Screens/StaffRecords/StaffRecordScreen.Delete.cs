// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.StaffRecords;

namespace Nx.Web.ViewModels.Screens.StaffRecords;

// Deleting the details of a person.
public sealed partial class StaffRecordScreen
{
    private long _deleteVersion;

    /// <summary>Gets a value indicating whether there are details and the caller may delete them.</summary>
    public bool CanDelete => this.CanManage && _isAdmin() && this.Record is { } record && record.RecordId != Guid.Empty;

    /// <summary>Gets the retention term in months, 0 for none, or null while it was not read.</summary>
    public int? RetentionMonths { get; private set; }

    /// <summary>Gets a value indicating whether deleting waits to be confirmed.</summary>
    public bool IsConfirmingDelete { get; private set; }

    /// <summary>Reads the retention term where the page has to explain why the details cannot be deleted yet.</summary>
    public async Task LoadRetentionAsync(CancellationToken ct = default)
    {
        IStaffRecordSocketClient? client = _client();
        if (client is null || !this.CanDelete || this.Record is not { RemovableAsMistake: false, RetentionOver: false })
        {
            return;
        }

        int generation = _generation;
        try
        {
            (OpStatus status, int months) = await client.GetRetentionAsync(ct).ConfigureAwait(false);
            if (generation == _generation && status == OpStatus.Ok)
            {
                this.RetentionMonths = months;
                this.Changed?.Invoke();
            }
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            // The page then says only that the details cannot be deleted yet.
        }
    }

    /// <summary>Asks before deleting.</summary>
    public void AskDelete()
    {
        if (this.CanDelete && this.Record is { } record && (record.RemovableAsMistake || record.RetentionOver))
        {
            this.Open();
            _deleteVersion = record.Version;
            this.IsConfirmingDelete = true;
            this.Changed?.Invoke();
        }
    }

    /// <summary>Deletes the details. Never sent again on its own.</summary>
    /// <returns>True once they are gone.</returns>
    public async Task<bool> DeleteAsync(CancellationToken ct = default)
    {
        IStaffRecordSocketClient? client = _client();
        if (client is null || this.IsBusy || !this.IsConfirmingDelete || !this.CanDelete || this.Record is not { } record)
        {
            return false;
        }

        int generation = _generation;
        Guid id = record.RecordId;
        this.IsBusy = true;
        this.ActionErrorKey = null;
        this.Changed?.Invoke();
        try
        {
            OpStatus status;
            try
            {
                status = await client.DeleteAsync(id, _deleteVersion, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
            {
                (OpStatus read, _) = await client.GetAsync(id, ct).ConfigureAwait(false);
                if (read != OpStatus.NotFound)
                {
                    throw;
                }

                status = OpStatus.Ok;
            }

            if (status == OpStatus.Stale)
            {
                (OpStatus read, StaffRecordSnapshot? present) = await client.GetAsync(id, ct).ConfigureAwait(false);
                if (generation != _generation)
                {
                    return false;
                }

                if (read == OpStatus.Ok && present is not null)
                {
                    this.Record = present;
                    _deleteVersion = present.Version;
                }
                else
                {
                    status = read;
                }
            }

            if (generation != _generation)
            {
                return false;
            }

            // Gone already is what was asked for.
            if (status is OpStatus.Ok or OpStatus.NotFound)
            {
                this.Forget();
                return true;
            }

            this.ActionErrorKey = status == OpStatus.Conflict ? "Staff_Delete_Refused"
                : status == OpStatus.Forbidden ? "Staff_Delete_NeedsAdmin"
                : status == OpStatus.Stale ? "Staff_Error_StaleRemoval"
                : ScreenErrors.ForStatus(status);
            return false;
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            if (generation == _generation)
            {
                this.ActionErrorKey = ScreenErrors.ForException(ex);
            }

            return false;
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
}
