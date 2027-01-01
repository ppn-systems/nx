// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Identity.StaffRecords;

namespace Nx.Web.ViewModels.Screens.StaffRecords.RecordFiles;

// Correcting and deleting a file.
public sealed partial class StaffFilesScreen
{
    /// <summary>Gets the dialog that corrects a file, or null.</summary>
    public StaffFileForm? Edit { get; private set; }

    /// <summary>Gets the file whose deletion waits to be confirmed, or null.</summary>
    public StaffFile? Deletion { get; private set; }

    /// <summary>Gets a value indicating whether a change or a deletion is being sent.</summary>
    public bool IsBusy { get; private set; }

    /// <summary>Gets the localization key of why the last change or deletion did not happen, or null.</summary>
    public string? ActionErrorKey { get; private set; }

    /// <summary>Opens the dialog of a file.</summary>
    public void OpenEdit(StaffFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (this.CanManage)
        {
            this.ActionErrorKey = null;
            this.Edit = new StaffFileForm(file);
            this.Changed?.Invoke();
        }
    }

    /// <summary>Asks before a file is deleted.</summary>
    public void AskDelete(StaffFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (this.CanManage)
        {
            this.ActionErrorKey = null;
            this.Deletion = file;
            this.Changed?.Invoke();
        }
    }

    /// <summary>Closes the dialog or the question.</summary>
    public void CancelChange()
    {
        this.Edit = null;
        this.Deletion = null;
        this.ActionErrorKey = null;
        this.Changed?.Invoke();
    }

    /// <summary>Saves the corrected name, kind and row.</summary>
    public async Task SaveEditAsync(CancellationToken ct = default)
    {
        if (_client() is not { } client || this.IsBusy || !this.CanManage || this.Edit is not { } form || _record.Record is not { } record)
        {
            return;
        }

        StaffFileEdit edit = form.Edit();
        if (!StaffFileRules.IsIdCard(edit.Kind) && edit.Name.Length == 0)
        {
            this.ActionErrorKey = "StaffFile_Error_Name";
            this.Changed?.Invoke();
            return;
        }

        int generation = _generation;
        this.IsBusy = true;
        this.ActionErrorKey = null;
        this.Changed?.Invoke();
        try
        {
            OpStatus status = await client.ChangeFileAsync(form.FileId, form.Version, edit, ct).ConfigureAwait(false);
            if (generation != _generation || this.Edit != form)
            {
                return;
            }

            if (status == OpStatus.Stale)
            {
                await this.LoadAsync(ct).ConfigureAwait(false);
                StaffFile? present = this.Files?.FirstOrDefault(f => f.FileId == form.FileId);
                if (present is null)
                {
                    this.ActionErrorKey = "StaffFile_Error_Gone";
                    return;
                }

                if (new StaffFileEdit(present.Kind, present.Name, present.ContractRowId, present.EventRowId) != edit)
                {
                    form.Present = present;
                    form.Version = present.Version;
                    this.ActionErrorKey = "StaffFile_Error_Stale";
                    return;
                }

                status = OpStatus.Ok;
            }

            if (status == OpStatus.Invalid && (edit.ContractRowId != Guid.Empty || edit.EventRowId != Guid.Empty))
            {
                await _record.LoadAsync(record.RecordId, ct).ConfigureAwait(false);
                form.ContractRowId = Guid.Empty;
                form.EventRowId = Guid.Empty;
                this.ActionErrorKey = "StaffFile_Error_RowGone";
                return;
            }

            if (status != OpStatus.Ok)
            {
                this.ActionErrorKey = status == OpStatus.NotFound ? "StaffFile_Error_Gone" : ScreenErrors.ForStatus(status);
                return;
            }

            this.Edit = null;
            if (StaffFileRules.EndsRemovalAsMistake(edit.Kind))
            {
                await _record.LoadAsync(record.RecordId, ct).ConfigureAwait(false);
            }

            await this.LoadAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            if (generation == _generation)
            {
                this.ActionErrorKey = ScreenErrors.ForException(ex);
            }
        }
        finally
        {
            this.IsBusy = false;
            this.Changed?.Invoke();
        }
    }

    /// <summary>Deletes the file that was asked about. A file already gone counts as deleted.</summary>
    public async Task DeleteAsync(CancellationToken ct = default)
    {
        if (_client() is not { } client || this.IsBusy || !this.CanManage || this.Deletion is not { } file)
        {
            return;
        }

        int generation = _generation;
        this.IsBusy = true;
        this.ActionErrorKey = null;
        this.Changed?.Invoke();
        try
        {
            OpStatus status = await client.DeleteFileAsync(file.FileId, ct).ConfigureAwait(false);
            if (generation != _generation)
            {
                return;
            }

            if (status is not (OpStatus.Ok or OpStatus.NotFound))
            {
                this.ActionErrorKey = status == OpStatus.Conflict ? "StaffFile_Error_DeleteHold" : ScreenErrors.ForStatus(status);
                return;
            }

            this.Deletion = null;
            await this.LoadAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            if (generation == _generation)
            {
                this.ActionErrorKey = ScreenErrors.ForException(ex);
            }
        }
        finally
        {
            this.IsBusy = false;
            this.Changed?.Invoke();
        }
    }
}
