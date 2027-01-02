// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.StaffRecords;

namespace Nx.Web.ViewModels.Screens.StaffRecords;

// The repeated rows: contracts with their annexes, pay, events and years.
public sealed partial class StaffRecordScreen
{
    /// <summary>Gets the dialog that adds or corrects a row, or null.</summary>
    public StaffRowForm? Row { get; private set; }

    /// <summary>Gets the question before a row is deleted, or null.</summary>
    public StaffRowDeletion? RowDeletion { get; private set; }

    /// <summary>Opens the dialog of a contract; an empty <paramref name="rowId"/> adds one.</summary>
    public void EditContract(Guid rowId = default)
    {
        if (this.CanManage && this.Record is { } record)
        {
            StaffContract? stored = record.Contracts.FirstOrDefault(r => r.RowId == rowId);
            this.OpenRow(new StaffContractForm(stored?.RowId ?? Guid.CreateVersion7(), stored?.ContractRowId ?? Guid.Empty, stored, record.Version));
        }
    }

    /// <summary>Opens the dialog that adds an annex to <paramref name="contractRowId"/>.</summary>
    public void AddAnnex(Guid contractRowId)
    {
        if (this.CanManage && this.Record is { } record && record.Contracts.Any(r => r.RowId == contractRowId && r.ContractRowId == Guid.Empty))
        {
            this.OpenRow(new StaffContractForm(Guid.CreateVersion7(), contractRowId, null, record.Version));
        }
    }

    /// <summary>Opens the dialog of a pay row; an empty <paramref name="rowId"/> adds one.</summary>
    public void EditPay(Guid rowId = default)
    {
        if (this.CanManage && this.Record is { } record)
        {
            StaffPayRow? stored = record.Pay.FirstOrDefault(r => r.RowId == rowId);
            this.OpenRow(new StaffPayForm(stored?.RowId ?? Guid.CreateVersion7(), stored, record.Version));
        }
    }

    /// <summary>Opens the dialog of an event; an empty <paramref name="rowId"/> adds one.</summary>
    public void EditEvent(Guid rowId = default)
    {
        if (this.CanManage && this.Record is { } record)
        {
            StaffEvent? stored = record.Events.FirstOrDefault(r => r.RowId == rowId);
            this.OpenRow(new StaffEventForm(stored?.RowId ?? Guid.CreateVersion7(), stored, record.Version));
        }
    }

    /// <summary>Opens the dialog of a year; an empty <paramref name="rowId"/> adds one.</summary>
    public void EditYear(Guid rowId = default)
    {
        if (this.CanManage && this.Record is { } record)
        {
            StaffYear? stored = record.Years.FirstOrDefault(r => r.RowId == rowId);
            this.OpenRow(new StaffYearForm(stored?.RowId ?? Guid.CreateVersion7(), stored, record.Version));
        }
    }

    /// <summary>Asks before a row is deleted.</summary>
    public void AskDeleteRow(StaffRowKind kind, Guid rowId)
    {
        if (this.CanManage && this.Record is { } record && record.RecordId != Guid.Empty)
        {
            this.Open();
            this.RowDeletion = new StaffRowDeletion(kind, rowId, record.Version);
            this.Changed?.Invoke();
        }
    }

    /// <summary>Saves the row of the open dialog.</summary>
    public async Task SaveRowAsync(CancellationToken ct = default)
    {
        IStaffRecordSocketClient? client = _client();
        if (client is null || this.IsBusy || !this.CanManage || this.Row is not { IsGone: false } form || this.Record is not { } record)
        {
            return;
        }

        (string? refused, Func<string?>? faulty) = form.Refusal(record);
        this.Refuse(refused, faulty);
        if (this.ActionErrorKey is not null)
        {
            this.Changed?.Invoke();
            return;
        }

        if (form is StaffPayForm pay && record.Protection != StaffProtectionState.Available)
        {
            pay.Salary.Empty();
        }

        int generation = _generation;
        Guid id = record.RecordId;
        this.IsBusy = true;
        this.Changed?.Invoke();
        try
        {
            if (id == Guid.Empty)
            {
                if (await this.EnsureShownAsync(client, record, generation, ct).ConfigureAwait(false) is not { } made)
                {
                    return;
                }

                id = made.RecordId;
                form.Version = made.Version;
            }

            bool protectedWrite = form.WritesProtected;
            OpStatus status;
            try
            {
                status = await form.SendAsync(client, id, form.Version, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (form.IsNew && ScreenErrors.IsTransport(ex, ct))
            {
                // The answer is lost: the row may be there. The next send uses the same id either way.
                (OpStatus read, StaffRecordSnapshot? present) = await client.GetAsync(id, ct).ConfigureAwait(false);
                if (read != OpStatus.Ok || present is null || !form.IsSavedIn(present))
                {
                    throw;
                }

                status = OpStatus.Ok;
            }

            for (int attempt = 0; status == OpStatus.Stale && generation == _generation; attempt++)
            {
                (OpStatus read, StaffRecordSnapshot? present) = await client.GetAsync(id, ct).ConfigureAwait(false);
                if (generation != _generation)
                {
                    return;
                }

                if (read != OpStatus.Ok || present is null)
                {
                    status = read == OpStatus.Ok ? OpStatus.Fault : read;
                    break;
                }

                this.Record = present;
                form.Version = present.Version;
                if (form.IsSavedIn(present))
                {
                    status = OpStatus.Ok;
                }
                else if (!form.IsNew && !form.IsStoredIn(present))
                {
                    // Somebody deleted it: sending it again would add it back.
                    form.IsGone = true;
                    this.ActionErrorKey = "Staff_Error_RowGone";
                    return;
                }
                else if (!protectedWrite && attempt == 0 && form.IsUntouchedIn(present))
                {
                    status = await form.SendAsync(client, id, form.Version, ct).ConfigureAwait(false);
                }
                else
                {
                    if (form.IsStoredIn(present))
                    {
                        form.IsNew = false;
                    }

                    form.Rebase(present);
                    this.ActionErrorKey = protectedWrite ? "Staff_Error_StaleProtected" : "Staff_Error_Stale";
                    return;
                }
            }

            if (generation != _generation)
            {
                return;
            }

            if (status != OpStatus.Ok)
            {
                (string key, Func<string?>? about) = status == OpStatus.Conflict ? form.ConflictRefusal()
                    : (status == OpStatus.NotFound ? "Staff_Error_SaveGone" : ScreenErrors.ForStatus(status), null);
                this.Refuse(key, about);
                return;
            }

            this.Cancel();
            await this.LoadAsync(id, ct).ConfigureAwait(false);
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
            if (form is StaffContractForm)
            {
                _written?.Invoke();
            }

            if (generation == _generation)
            {
                this.IsBusy = false;
                this.Changed?.Invoke();
            }
        }
    }

    /// <summary>Deletes the row of the question. Never sent again on its own.</summary>
    public async Task DeleteRowAsync(CancellationToken ct = default)
    {
        IStaffRecordSocketClient? client = _client();
        if (client is null || this.IsBusy || !this.CanManage || this.RowDeletion is not { } question || this.Record is not { } record)
        {
            return;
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
                status = await client.DeleteRowAsync(id, question.Version, question.Kind, question.RowId, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
            {
                (OpStatus read, StaffRecordSnapshot? present) = await client.GetAsync(id, ct).ConfigureAwait(false);
                if (read != OpStatus.Ok || present is null || question.IsStoredIn(present))
                {
                    throw;
                }

                status = OpStatus.Ok;
            }

            if (status is OpStatus.Stale or OpStatus.NotFound)
            {
                (OpStatus read, StaffRecordSnapshot? present) = await client.GetAsync(id, ct).ConfigureAwait(false);
                if (generation != _generation)
                {
                    return;
                }

                if (read == OpStatus.Ok && present is not null)
                {
                    this.Record = present;
                    question.Version = present.Version;
                    status = question.IsStoredIn(present) ? status : OpStatus.Ok;
                }
                else
                {
                    status = read;
                }
            }

            if (generation != _generation)
            {
                return;
            }

            if (status != OpStatus.Ok)
            {
                this.ActionErrorKey = status == OpStatus.Conflict ? "Staff_Error_HoldDelete"
                    : status == OpStatus.Stale ? "Staff_Error_StaleRemoval"
                    : status == OpStatus.NotFound ? "Staff_Error_SaveGone"
                    : ScreenErrors.ForStatus(status);
                return;
            }

            this.Cancel();
            await this.LoadAsync(id, ct).ConfigureAwait(false);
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
            if (question.Kind == StaffRowKind.Contract)
            {
                _written?.Invoke();
            }

            if (generation == _generation)
            {
                this.IsBusy = false;
                this.Changed?.Invoke();
            }
        }
    }

    private void OpenRow(StaffRowForm form)
    {
        this.Open();
        this.Row = form;
        this.Changed?.Invoke();
    }
}
