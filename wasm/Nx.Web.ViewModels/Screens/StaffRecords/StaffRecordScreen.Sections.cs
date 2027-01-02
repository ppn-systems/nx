// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.StaffRecords;

namespace Nx.Web.ViewModels.Screens.StaffRecords;

// The sections of papers, of pay and insurance, and of leaving.
public sealed partial class StaffRecordScreen
{
    /// <summary>Gets the form of the papers, or null.</summary>
    public StaffSectionForm<StaffPapers>? Papers { get; private set; }

    /// <summary>Gets what the form of the papers does with the ID number, or null.</summary>
    public StaffSecretForm? IdNumber { get; private set; }

    /// <summary>Gets the form of pay and insurance, or null.</summary>
    public StaffSectionForm<StaffPayInsurance>? PayInsurance { get; private set; }

    /// <summary>Gets what the form of pay and insurance does with the tax code, or null.</summary>
    public StaffSecretForm? TaxCode { get; private set; }

    /// <summary>Gets what the form of pay and insurance does with the account number, or null.</summary>
    public StaffSecretForm? AccountNumber { get; private set; }

    /// <summary>Gets the form of leaving, or null.</summary>
    public StaffSectionForm<StaffLeaving>? Leaving { get; private set; }

    /// <summary>
    /// Gets whether the account of the person is locked, or null when there is none or the server does not say it to this
    /// caller.
    /// </summary>
    public bool? AccountLocked { get; private set; }

    /// <summary>Gets a value indicating whether emptying the contact data of a person who left is offered.</summary>
    public bool OffersEmptyContacts { get; private set; }

    /// <summary>Opens the form of the papers.</summary>
    public void EditPapers()
    {
        if (this.CanManage && this.Record is { } record)
        {
            this.Open();
            this.Papers = new StaffSectionForm<StaffPapers>(record.Papers, record.Version);
            this.IdNumber = new StaffSecretForm(record.Papers.HasIdNumber);
            this.Changed?.Invoke();
        }
    }

    /// <summary>Opens the form of pay and insurance.</summary>
    public void EditPayInsurance()
    {
        if (this.CanManage && this.Record is { } record)
        {
            this.Open();
            this.PayInsurance = new StaffSectionForm<StaffPayInsurance>(record.PayInsurance, record.Version);
            this.TaxCode = new StaffSecretForm(record.PayInsurance.HasTaxCode);
            this.AccountNumber = new StaffSecretForm(record.PayInsurance.HasAccountNumber);
            this.Changed?.Invoke();
        }
    }

    /// <summary>Opens the form of leaving, for the first time or to correct it.</summary>
    public void EditLeaving()
    {
        if (this.CanManage && this.Record is { } record)
        {
            this.Open();
            this.Leaving = new StaffSectionForm<StaffLeaving>(record.Leaving, record.Version);
            _lockByHand = null;
            this.Changed?.Invoke();
        }
    }

    /// <summary>Empties the phone, the contact e-mail and the emergency contact of a person who left, in one save.</summary>
    public async Task EmptyContactsAsync(CancellationToken ct = default)
    {
        IStaffRecordSocketClient? client = _client();
        if (client is null || this.IsBusy || !this.OffersEmptyContacts || !this.CanManage || this.Record is not { } record)
        {
            return;
        }

        int generation = _generation;
        this.IsBusy = true;
        this.ActionErrorKey = null;
        this.Changed?.Invoke();
        try
        {
            StaffPersonal emptied = record.Personal with
            {
                Phone = string.Empty,
                Email = string.Empty,
                EmergencyName = string.Empty,
                EmergencyRelation = string.Empty,
                EmergencyPhone = string.Empty,
            };
            OpStatus status = await client.SavePersonalAsync(record.RecordId, record.Version, emptied, ct).ConfigureAwait(false);
            if (generation != _generation)
            {
                return;
            }

            // It removes what is stored, so it is never sent again on its own.
            if (status == OpStatus.Ok)
            {
                this.OffersEmptyContacts = false;
            }
            else
            {
                this.ActionErrorKey = status == OpStatus.Conflict ? "Staff_Error_Hold"
                    : status == OpStatus.Stale ? "Staff_Error_StaleRemoval"
                    : ScreenErrors.ForStatus(status);
            }

            await this.LoadAsync(record.RecordId, ct).ConfigureAwait(false);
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
            if (generation == _generation)
            {
                this.IsBusy = false;
                this.Changed?.Invoke();
            }
        }
    }

    /// <summary>Leaves the contact data as it is.</summary>
    public void KeepContacts()
    {
        this.OffersEmptyContacts = false;
        this.ActionErrorKey = null;
    }

    private async Task SavePapersAsync(CancellationToken ct)
    {
        if (this.Papers is not { } form || this.IdNumber is not { } number || this.Record is not { } record)
        {
            return;
        }

        StaffPapers draft = form.Draft;
        if (!StaffFigures.IsAllowedDate(draft.IssueDate) || !StaffFigures.IsAllowedDate(draft.Expiry))
        {
            this.Refuse("Staff_Error_Date", this.BadDateField);
            return;
        }

        // Without protection the number cannot be set, and everything else can be saved.
        if (record.Protection != StaffProtectionState.Available)
        {
            number.Empty();
        }

        StaffSecretEdit edit = number.Edit();
        StaffPapersEdit papers = new(draft.Kind, edit, draft.IssueDate, draft.IssuePlace.Trim(), draft.Expiry);
        StaffPapers typed = Clean(draft) with { HasIdNumber = number.IsStoredAfterSave };
        bool removes = edit.Action != StaffValueAction.Keep;
        _ = await this.SaveSectionAsync(
            form,
            static r => r.Papers,
            Clean,
            typed,
            !removes,
            (client, id, version, token) => client.SavePapersAsync(id, version, papers, token),
            (status, stored, _) => status == OpStatus.Stale && removes ? ("Staff_Error_StaleProtected", null)
                : Refusal(
                    status,
                    codeChanged: false,
                    emptied: edit.Action == StaffValueAction.Clear
                        || (stored.Kind != StaffPaperKind.NotGiven && typed.Kind == StaffPaperKind.NotGiven)
                        || Emptied(stored.IssuePlace, typed.IssuePlace)
                        || (stored.IssueDate != 0 && typed.IssueDate == 0)
                        || (stored.Expiry != 0 && typed.Expiry == 0)),
            ct).ConfigureAwait(false);
        _written?.Invoke();
    }

    private Task SavePayInsuranceAsync(CancellationToken ct)
    {
        if (this.PayInsurance is not { } form || this.TaxCode is not { } tax || this.AccountNumber is not { } account || this.Record is not { } record)
        {
            return Task.CompletedTask;
        }

        StaffPayInsurance draft = form.Draft;
        bool pays = draft.SocialInsurance == StaffSocialInsurance.Yes;
        int since = pays ? draft.SocialInsuranceSince : 0;
        if (pays && since == 0)
        {
            this.Refuse("Staff_Error_InsuranceSince", static () => "si-since");
            return Task.CompletedTask;
        }

        if (!StaffFigures.IsAllowedDate(since))
        {
            this.Refuse("Staff_Error_Date", this.BadDateField);
            return Task.CompletedTask;
        }

        if (record.Protection != StaffProtectionState.Available)
        {
            tax.Empty();
            account.Empty();
        }

        StaffSecretEdit taxEdit = tax.Edit();
        StaffSecretEdit accountEdit = account.Edit();
        StaffPayInsuranceEdit saved = new(draft.SocialInsurance, since, taxEdit, draft.Bank.Trim(), accountEdit);
        StaffPayInsurance typed = Clean(draft) with
        {
            SocialInsuranceSince = since,
            HasTaxCode = tax.IsStoredAfterSave,
            HasAccountNumber = account.IsStoredAfterSave,
        };
        bool removes = taxEdit.Action != StaffValueAction.Keep || accountEdit.Action != StaffValueAction.Keep;
        return this.SaveSectionAsync(
            form,
            static r => r.PayInsurance,
            Clean,
            typed,
            !removes,
            (client, id, version, token) => client.SavePayInsuranceAsync(id, version, saved, token),
            (status, stored, _) => status == OpStatus.Stale && removes ? ("Staff_Error_StaleProtected", null)
                : Refusal(
                    status,
                    codeChanged: false,
                    emptied: taxEdit.Action == StaffValueAction.Clear || accountEdit.Action == StaffValueAction.Clear
                        || Emptied(stored.Bank, typed.Bank)
                        || (stored.SocialInsurance != StaffSocialInsurance.NotAnswered && typed.SocialInsurance == StaffSocialInsurance.NotAnswered)
                        || (stored.SocialInsuranceSince != 0 && typed.SocialInsuranceSince == 0)),
            ct);
    }

    private async Task<bool> SaveLeavingAsync(CancellationToken ct)
    {
        if (this.Leaving is not { } form)
        {
            return false;
        }

        StaffLeaving typed = Clean(form.Draft);
        if (typed.Date == 0 && typed.Reason.Length > 0)
        {
            this.Refuse("Staff_Error_LeavingDate", static () => "sl-date");
            return false;
        }

        if (!StaffFigures.IsAllowedDate(typed.Date))
        {
            this.Refuse("Staff_Error_Date", this.BadDateField);
            return false;
        }

        // Taking a leaving date back removes what is stored.
        bool removes = typed.Date == 0 && form.Opened.Date != 0;
        bool saved = await this.SaveSectionAsync(
            form,
            static r => r.Leaving,
            Clean,
            typed,
            !removes,
            (client, id, version, token) => client.SaveLeavingAsync(id, version, typed, token),
            (status, stored, _) => status == OpStatus.Stale && removes ? ("Staff_Error_StaleRemoval", null)
                : Refusal(status, codeChanged: false, emptied: (stored.Date != 0 && typed.Date == 0) || Emptied(stored.Reason, typed.Reason)),
            ct).ConfigureAwait(false);
        _written?.Invoke();
        if (saved && typed.Date != 0 && this.Record is { } record && record.AccountMemberId == Guid.Empty
            && (record.Personal.Phone.Length > 0 || record.Personal.Email.Length > 0 || record.Personal.EmergencyName.Length > 0
                || record.Personal.EmergencyRelation.Length > 0 || record.Personal.EmergencyPhone.Length > 0))
        {
            this.OffersEmptyContacts = true;
            this.Changed?.Invoke();
        }

        return saved;
    }

    private static StaffPapers Clean(StaffPapers p) => p with { IssuePlace = p.IssuePlace.Trim() };

    private static StaffPayInsurance Clean(StaffPayInsurance p) => p with { Bank = p.Bank.Trim() };

    private static StaffLeaving Clean(StaffLeaving l) => l with { Reason = l.Reason.Trim() };
}
