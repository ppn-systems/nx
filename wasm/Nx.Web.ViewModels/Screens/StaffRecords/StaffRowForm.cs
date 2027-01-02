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

/// <summary>
/// The dialog that adds or corrects one repeated row. The id of the row is made when the dialog opens and stays, so that
/// sending it again after a lost answer makes one row.
/// </summary>
public abstract class StaffRowForm
{
    private protected StaffRowForm(Guid rowId, bool isNew, long version)
    {
        this.RowId = rowId;
        this.IsNew = isNew;
        this.Version = version;
    }

    /// <summary>Gets the id of the row.</summary>
    public Guid RowId { get; }

    /// <summary>Gets a value indicating whether the row is being added.</summary>
    public bool IsNew { get; internal set; }

    /// <summary>Gets the version the next save names.</summary>
    public long Version { get; internal set; }

    /// <summary>Gets a value indicating whether the row being corrected was deleted meanwhile.</summary>
    public bool IsGone { get; internal set; }

    // A write that sets or clears a protected value is never repeated on its own.
    internal virtual bool WritesProtected => false;

    // What the server would refuse, said before anything is sent.
    internal abstract (string? Key, Func<string?>? Field) Refusal(StaffRecordSnapshot record);

    internal abstract Task<OpStatus> SendAsync(IStaffRecordSocketClient client, Guid recordId, long version, CancellationToken ct);

    // Whether the record holds this row with what was typed.
    internal abstract bool IsSavedIn(StaffRecordSnapshot record);

    internal abstract bool IsStoredIn(StaffRecordSnapshot record);

    // Whether the row is stored as it was when the dialog opened, or not at all for one being added.
    internal abstract bool IsUntouchedIn(StaffRecordSnapshot record);

    // Takes the stored row as what the dialog stands on, to show it beside what is typed.
    internal abstract void Rebase(StaffRecordSnapshot record);

    // What a refusal with "conflict" means for this row.
    internal abstract (string Key, Func<string?>? Field) ConflictRefusal();
}

/// <summary>A contract, or an annex of one.</summary>
public sealed class StaffContractForm : StaffRowForm
{
    internal StaffContractForm(Guid rowId, Guid contractRowId, StaffContract? stored, long version)
        : base(rowId, stored is null, version)
    {
        this.ContractRowId = contractRowId;
        this.Opened = stored;
        this.Type = stored is { Type: not StaffContractType.NotGiven } ? stored.Type : null;
        this.Number = stored?.Number ?? string.Empty;
        this.SigningDate = stored?.SigningDate ?? 0;
        this.Expiry = stored?.Expiry ?? 0;
    }

    /// <summary>Gets the contract this is an annex of, or empty for a contract.</summary>
    public Guid ContractRowId { get; }

    /// <summary>Gets a value indicating whether this is an annex.</summary>
    public bool IsAnnex => this.ContractRowId != Guid.Empty;

    /// <summary>Gets or sets the type of a contract; null until one is chosen.</summary>
    public StaffContractType? Type { get; set; }

    /// <summary>Gets or sets the number.</summary>
    public string Number { get; set; }

    /// <summary>Gets or sets the day it was signed.</summary>
    public int SigningDate { get; set; }

    /// <summary>Gets or sets the day a contract ends; 0 is none.</summary>
    public int Expiry { get; set; }

    /// <summary>Gets the stored row after somebody else changed it, or null.</summary>
    public StaffContract? Present { get; private set; }

    private StaffContract? Opened { get; set; }

    private StaffContract Typed => new(
        this.RowId,
        this.ContractRowId,
        this.IsAnnex ? StaffContractType.NotGiven : this.Type ?? StaffContractType.NotGiven,
        this.Number.Trim(),
        this.SigningDate,
        this.IsAnnex ? 0 : this.Expiry);

    internal override (string? Key, Func<string?>? Field) Refusal(StaffRecordSnapshot record)
        => !this.IsAnnex && this.Type is null ? ("Staff_Error_ContractType", static () => "sr-type")
            : this.SigningDate == 0 ? ("Staff_Error_SigningDate", static () => "sr-signed")
            : !StaffFigures.IsAllowedDate(this.SigningDate) || !StaffFigures.IsAllowedDate(this.Expiry)
                ? ("Staff_Error_Date", () => StaffFigures.IsAllowedDate(this.SigningDate) ? "sr-expiry" : "sr-signed")
            : (this.IsNew && record.Contracts.Count >= StaffLimits.MaxContracts ? "Staff_Limit_Contracts" : null, null);

    internal override Task<OpStatus> SendAsync(IStaffRecordSocketClient client, Guid recordId, long version, CancellationToken ct)
        => client.SaveContractAsync(recordId, version, this.Typed, ct);

    internal override bool IsSavedIn(StaffRecordSnapshot record) => this.Find(record) == this.Typed;

    internal override bool IsStoredIn(StaffRecordSnapshot record) => this.Find(record) is not null;

    internal override bool IsUntouchedIn(StaffRecordSnapshot record) => this.Find(record) == this.Opened;

    internal override void Rebase(StaffRecordSnapshot record)
    {
        this.Present = this.Find(record);
        this.Opened = this.Present;
    }

    internal override (string Key, Func<string?>? Field) ConflictRefusal()
        => (this.IsNew ? "Staff_Error_RowRefused"
            : this.Opened is { } was && ((was.Number.Length > 0 && this.Number.Trim().Length == 0) || (was.Expiry != 0 && this.Expiry == 0))
                ? "Staff_Error_Hold"
                : "Staff_Error_RowRefused", null);

    private StaffContract? Find(StaffRecordSnapshot record) => record.Contracts.FirstOrDefault(r => r.RowId == this.RowId);
}

/// <summary>A pay row: the date, a salary or a grade.</summary>
public sealed class StaffPayForm : StaffRowForm
{
    internal StaffPayForm(Guid rowId, StaffPayRow? stored, long version)
        : base(rowId, stored is null, version)
    {
        this.Opened = stored;
        this.EffectiveDate = stored?.EffectiveDate ?? 0;
        this.PayGrade = stored?.PayGrade ?? string.Empty;
        this.Salary = new StaffSecretForm(stored?.HasSalary ?? false);
    }

    /// <summary>Gets or sets the day it counts from.</summary>
    public int EffectiveDate { get; set; }

    /// <summary>Gets or sets the pay grade.</summary>
    public string PayGrade { get; set; }

    /// <summary>Gets what happens to the salary.</summary>
    public StaffSecretForm Salary { get; }

    /// <summary>Gets the stored row after somebody else changed it, or null.</summary>
    public StaffPayRow? Present { get; private set; }

    private StaffPayRow? Opened { get; set; }

    internal override bool WritesProtected => this.Salary.Chosen != StaffValueAction.Keep;

    internal override (string? Key, Func<string?>? Field) Refusal(StaffRecordSnapshot record)
    {
        if (this.EffectiveDate == 0)
        {
            return ("Staff_Error_EffectiveDate", static () => "sr-effective");
        }

        if (!StaffFigures.IsAllowedDate(this.EffectiveDate))
        {
            return ("Staff_Error_Date", static () => "sr-effective");
        }

        if (this.Salary.Chosen == StaffValueAction.Set && !StaffFigures.TryReadSalary(this.Salary.Text, out _))
        {
            return ("Staff_Error_Salary", static () => "sr-salary");
        }

        return !this.Salary.IsStoredAfterSave && this.PayGrade.Trim().Length == 0 ? ("Staff_Error_PayNeeds", static () => "sr-grade")
            : (this.IsNew && record.Pay.Count >= StaffLimits.MaxPayRows ? "Staff_Limit_Pay" : null, null);
    }

    internal override Task<OpStatus> SendAsync(IStaffRecordSocketClient client, Guid recordId, long version, CancellationToken ct)
    {
        StaffValueAction action = this.Salary.Chosen;
        long salary = 0;
        if (action == StaffValueAction.Set)
        {
            _ = StaffFigures.TryReadSalary(this.Salary.Text, out salary);
        }

        return client.SavePayAsync(recordId, version, new StaffPayEdit(this.RowId, this.EffectiveDate, action, salary, this.PayGrade.Trim()), ct);
    }

    // The page sees only that a salary is entered, never which.
    internal override bool IsSavedIn(StaffRecordSnapshot record)
        => !this.WritesProtected && this.Find(record) is { } row
            && row.EffectiveDate == this.EffectiveDate && row.PayGrade == this.PayGrade.Trim() && row.HasSalary == this.Salary.IsStored;

    internal override bool IsStoredIn(StaffRecordSnapshot record) => this.Find(record) is not null;

    internal override bool IsUntouchedIn(StaffRecordSnapshot record) => this.Find(record) == this.Opened;

    internal override void Rebase(StaffRecordSnapshot record)
    {
        this.Present = this.Find(record);
        this.Opened = this.Present;
        if (this.Present is { } row)
        {
            this.Salary.IsStored = row.HasSalary;
        }
    }

    internal override (string Key, Func<string?>? Field) ConflictRefusal()
        => (this.IsNew ? "Staff_Error_RowRefused"
            : this.Opened is { } was
                && ((was.HasSalary && this.Salary.Chosen == StaffValueAction.Clear) || (was.PayGrade.Length > 0 && this.PayGrade.Trim().Length == 0))
                ? "Staff_Error_Hold"
                : "Staff_Error_RowRefused", null);

    private StaffPayRow? Find(StaffRecordSnapshot record) => record.Pay.FirstOrDefault(r => r.RowId == this.RowId);
}

/// <summary>Training, discipline, an accident or an occupational disease.</summary>
public sealed class StaffEventForm : StaffRowForm
{
    internal StaffEventForm(Guid rowId, StaffEvent? stored, long version)
        : base(rowId, stored is null, version)
    {
        this.Opened = stored;
        this.Kind = stored?.Kind;
        this.Date = stored?.Date ?? 0;
        this.Text = stored?.Text ?? string.Empty;
    }

    /// <summary>Gets or sets the kind; null until one is chosen.</summary>
    public StaffEventKind? Kind { get; set; }

    /// <summary>Gets or sets the day.</summary>
    public int Date { get; set; }

    /// <summary>Gets or sets what happened.</summary>
    public string Text { get; set; }

    /// <summary>Gets the stored row after somebody else changed it, or null.</summary>
    public StaffEvent? Present { get; private set; }

    private StaffEvent? Opened { get; set; }

    private StaffEvent Typed => new(this.RowId, this.Kind ?? StaffEventKind.NotGiven, this.Date, this.Text.Trim());

    internal override (string? Key, Func<string?>? Field) Refusal(StaffRecordSnapshot record)
        => this.Kind is null ? ("Staff_Error_EventKind", static () => "sr-kind")
            : this.Date == 0 ? ("Staff_Error_EventDate", static () => "sr-date")
            : !StaffFigures.IsAllowedDate(this.Date) ? ("Staff_Error_Date", static () => "sr-date")
            : this.Text.Trim().Length == 0 ? ("Staff_Error_EventText", static () => "sr-text")
            : (this.IsNew && record.Events.Count >= StaffLimits.MaxEvents ? "Staff_Limit_Events" : null, null);

    internal override Task<OpStatus> SendAsync(IStaffRecordSocketClient client, Guid recordId, long version, CancellationToken ct)
        => client.SaveEventAsync(recordId, version, this.Typed, ct);

    internal override bool IsSavedIn(StaffRecordSnapshot record) => this.Find(record) == this.Typed;

    internal override bool IsStoredIn(StaffRecordSnapshot record) => this.Find(record) is not null;

    internal override bool IsUntouchedIn(StaffRecordSnapshot record) => this.Find(record) == this.Opened;

    internal override void Rebase(StaffRecordSnapshot record)
    {
        this.Present = this.Find(record);
        this.Opened = this.Present;
    }

    internal override (string Key, Func<string?>? Field) ConflictRefusal() => ("Staff_Error_RowRefused", null);

    private StaffEvent? Find(StaffRecordSnapshot record) => record.Events.FirstOrDefault(r => r.RowId == this.RowId);
}

/// <summary>Days off and overtime of one year.</summary>
public sealed class StaffYearForm : StaffRowForm
{
    internal StaffYearForm(Guid rowId, StaffYear? stored, long version)
        : base(rowId, stored is null, version)
    {
        this.Opened = stored;
        this.Year = stored?.Year.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
        this.DaysOff = stored is null ? string.Empty : StaffFigures.ShowTenths(stored.DaysOffTenths);
        this.Overtime = stored is null ? string.Empty : StaffFigures.ShowTenths(stored.OvertimeTenths);
    }

    /// <summary>Gets or sets the year.</summary>
    public string Year { get; set; }

    /// <summary>Gets or sets the days off.</summary>
    public string DaysOff { get; set; }

    /// <summary>Gets or sets the hours of overtime.</summary>
    public string Overtime { get; set; }

    /// <summary>Gets the stored row after somebody else changed it, or null.</summary>
    public StaffYear? Present { get; private set; }

    private StaffYear? Opened { get; set; }

    internal override (string? Key, Func<string?>? Field) Refusal(StaffRecordSnapshot record)
    {
        if (this.Read() is not { } typed)
        {
            return !int.TryParse(this.Year.Trim(), out int year) || year is < StaffLimits.MinYear or > StaffLimits.MaxYear
                ? ("Staff_Error_Year", static () => "sr-year")
                : (this.DaysOff.Trim().Length == 0 || this.Overtime.Trim().Length == 0 ? "Staff_Error_FiguresNeeded" : "Staff_Error_Figures",
                    () => StaffFigures.TryReadTenths(this.DaysOff, StaffLimits.MaxDaysOffTenths, out _) ? "sr-hours" : "sr-days");
        }

        return record.Years.Any(r => r.Year == typed.Year && r.RowId != this.RowId) ? this.ConflictRefusal()
            : (this.IsNew && record.Years.Count >= StaffLimits.MaxYears ? "Staff_Limit_Years" : null, null);
    }

    internal override Task<OpStatus> SendAsync(IStaffRecordSocketClient client, Guid recordId, long version, CancellationToken ct)
        => client.SaveYearAsync(recordId, version, this.Read()!, ct);

    internal override bool IsSavedIn(StaffRecordSnapshot record) => this.Find(record) is { } row && row == this.Read();

    internal override bool IsStoredIn(StaffRecordSnapshot record) => this.Find(record) is not null;

    internal override bool IsUntouchedIn(StaffRecordSnapshot record) => this.Find(record) == this.Opened;

    internal override void Rebase(StaffRecordSnapshot record)
    {
        this.Present = this.Find(record);
        this.Opened = this.Present;
    }

    internal override (string Key, Func<string?>? Field) ConflictRefusal() => ("Staff_Error_YearThere", static () => "sr-year");

    private StaffYear? Read()
        => int.TryParse(this.Year.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int year)
            && year is >= StaffLimits.MinYear and <= StaffLimits.MaxYear
            && StaffFigures.TryReadTenths(this.DaysOff, StaffLimits.MaxDaysOffTenths, out int days)
            && StaffFigures.TryReadTenths(this.Overtime, StaffLimits.MaxOvertimeTenths, out int hours)
                ? new StaffYear(this.RowId, year, days, hours)
                : null;

    private StaffYear? Find(StaffRecordSnapshot record) => record.Years.FirstOrDefault(r => r.RowId == this.RowId);
}
