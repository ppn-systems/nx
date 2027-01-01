// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.StaffRecords;
using Nx.Web.ViewModels.Screens.StaffRecords;

namespace Nx.Web.ViewModels.Screens.People;

/// <summary>One of the two entries to merge, as it was read before the question.</summary>
public sealed record MergeSide(
    Guid RecordId,
    Guid AccountId,
    string Name,
    string EmployeeCode,
    string Position,
    string Email,
    StaffRecordSnapshot? Record);

/// <summary>
/// Makes one person of two entries: an account without a record joins a record, or one record of two stays. Both are read
/// before the question, and after a lost answer they are read again to see whether it happened.
/// </summary>
public sealed class PersonMerge
{
    private readonly Func<IStaffRecordSocketClient?> _client;
    private readonly Func<string, bool> _can;
    private readonly Action? _written;
    private readonly Func<bool> _isAdmin;
    private int _generation;

    /// <summary>Initializes a closed flow.</summary>
    public PersonMerge(Func<IStaffRecordSocketClient?> client, Func<string, bool> can, Func<bool> isAdmin, TimeProvider time, Action? written = null)
    {
        ArgumentNullException.ThrowIfNull(isAdmin);
        _client = client;
        _can = can;
        _written = written;
        _isAdmin = isAdmin;
        this.List = new PeopleListScreen(client, can, time);
    }

    /// <summary>Gets the search for the other entry.</summary>
    public PeopleListScreen List { get; }

    /// <summary>Gets a value indicating whether the flow is open.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>Gets the entry the page shows.</summary>
    public MergeSide? Current { get; private set; }

    /// <summary>Gets the other entry once picked; with it the question is shown.</summary>
    public MergeSide? Other { get; private set; }

    /// <summary>Gets a value indicating whether an entry goes away for good: two records become one.</summary>
    public bool RemovesRecord => this.Current?.RecordId != Guid.Empty && this.Other?.RecordId != Guid.Empty;

    /// <summary>Gets a value indicating whether a request is in flight.</summary>
    public bool IsBusy { get; private set; }

    /// <summary>Gets the localization key of why the two cannot be merged, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Opens the search for the entry to merge <paramref name="current"/> with.</summary>
    public Task OpenAsync(MergeSide current, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (!AdminRights.CanManageStaffRecords(_can))
        {
            return Task.CompletedTask;
        }

        this.Close();
        this.Current = current;
        this.IsOpen = true;
        return this.List.ShowAsync(new StaffListFilter(StaffEmploymentFilter.All), ct);
    }

    /// <summary>Closes the flow and drops what it holds.</summary>
    public void Close()
    {
        _generation++;
        this.IsOpen = false;
        this.IsBusy = false;
        this.Current = null;
        this.Other = null;
        this.ErrorKey = null;
        this.List.Clear();
    }

    /// <summary>Goes back from the question to the search.</summary>
    public void Back()
    {
        this.Other = null;
        this.ErrorKey = null;
    }

    /// <summary>Returns whether <paramref name="row"/> is the entry the page shows.</summary>
    public bool IsCurrent(PersonRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return this.Current is { } current
            && ((row.RecordId != Guid.Empty && row.RecordId == current.RecordId)
                || (row.AccountMemberId != Guid.Empty && row.AccountMemberId == current.AccountId));
    }

    /// <summary>Returns whether <paramref name="row"/> cannot be chosen because both have an account.</summary>
    public bool HasSecondAccount(PersonRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return this.Current?.AccountId != Guid.Empty && row.AccountMemberId != Guid.Empty;
    }

    /// <summary>Reads both entries and either asks, or says why the two cannot be merged.</summary>
    public async Task ChooseAsync(PersonRow row, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(row);
        IStaffRecordSocketClient? client = _client();
        if (client is null || this.IsBusy || this.Current is not { } current || this.IsCurrent(row) || this.HasSecondAccount(row))
        {
            return;
        }

        int generation = _generation;
        this.IsBusy = true;
        this.ErrorKey = null;
        try
        {
            MergeSide? mine = await ReadAsync(client, current, ct).ConfigureAwait(false);
            MergeSide? theirs = await ReadAsync(
                client,
                new MergeSide(row.RecordId, row.AccountMemberId, row.Name, row.EmployeeCode, row.Position, row.AccountEmail.Length > 0 ? row.AccountEmail : row.ContactEmail, null),
                ct).ConfigureAwait(false);
            if (generation != _generation)
            {
                return;
            }

            if (mine is null || theirs is null)
            {
                this.ErrorKey = "Staff_Error_Stale";
                return;
            }

            string? refusal = this.Refusal(mine, theirs);
            if (refusal is not null)
            {
                this.ErrorKey = refusal;
                return;
            }

            this.Current = mine;
            this.Other = theirs;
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
            if (generation == _generation)
            {
                this.IsBusy = false;
            }
        }
    }

    /// <summary>Merges the two entries of the question.</summary>
    /// <returns>The record that stays, or <see cref="Guid.Empty"/> while the question stays open.</returns>
    public async Task<Guid> ConfirmAsync(CancellationToken ct = default)
    {
        IStaffRecordSocketClient? client = _client();
        if (client is null || this.IsBusy || this.Current is not { } mine || this.Other is not { } theirs || !AdminRights.CanManageStaffRecords(_can))
        {
            return Guid.Empty;
        }

        int generation = _generation;
        this.IsBusy = true;
        this.ErrorKey = null;
        try
        {
            OpStatus status;
            Guid kept;
            if (mine.RecordId != Guid.Empty && theirs.RecordId != Guid.Empty)
            {
                (status, kept) = await client
                    .MergeAsync(mine.RecordId, mine.Record!.Version, theirs.RecordId, theirs.Record!.Version, ct)
                    .ConfigureAwait(false);
            }
            else
            {
                (MergeSide record, MergeSide account) = mine.RecordId != Guid.Empty ? (mine, theirs) : (theirs, mine);
                kept = record.RecordId;
                status = await client.SetAccountAsync(record.RecordId, record.Record!.Version, account.AccountId, ct).ConfigureAwait(false);
            }

            if (status is OpStatus.NotFound or OpStatus.Stale)
            {
                // An earlier send whose answer was lost may have done it.
                Guid done = await DoneAsync(client, mine, theirs, ct).ConfigureAwait(false);
                if (done != Guid.Empty)
                {
                    status = OpStatus.Ok;
                    kept = done;
                }
            }

            if (generation != _generation)
            {
                return Guid.Empty;
            }

            if (status != OpStatus.Ok)
            {
                this.ErrorKey = status == OpStatus.Forbidden ? "Person_Error_NeedsAdmin"
                    : status == OpStatus.Conflict ? "Merge_Error_Conflict"
                    : status == OpStatus.Stale ? "Merge_Error_Stale"
                    : ScreenErrors.ForStatus(status);
                return Guid.Empty;
            }

            this.Close();
            return kept;
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            if (generation == _generation)
            {
                this.ErrorKey = ScreenErrors.ForException(ex);
            }

            return Guid.Empty;
        }
        finally
        {
            _written?.Invoke();
            if (generation == _generation)
            {
                this.IsBusy = false;
            }
        }
    }

    // What the server would refuse is said before the question, in words that name the way out.
    private string? Refusal(MergeSide mine, MergeSide theirs)
    {
        if (mine.AccountId != Guid.Empty && theirs.AccountId != Guid.Empty)
        {
            return "Merge_Error_TwoAccounts";
        }

        if (mine.Record is not { } a || theirs.Record is not { } b)
        {
            return null;
        }

        if (HasDetails(a) && HasDetails(b))
        {
            return a.RemovableAsMistake || a.RetentionOver || b.RemovableAsMistake || b.RetentionOver
                ? "Merge_Error_BothDetailsDelete"
                : "Merge_Error_BothDetails";
        }

        return _isAdmin() ? null : "Person_Error_NeedsAdmin";
    }

    // Anything beyond a name, a contact e-mail and an account. Files are not seen from here; the server judges those.
    private static bool HasDetails(StaffRecordSnapshot r)
        => !r.RemovableAsMistake
            || r.Personal != new StaffPersonal(r.Personal.Name, Email: r.Personal.Email)
            || r.Work != new StaffWork(ManagerName: r.Work.ManagerName)
            || r.Leaving != new StaffLeaving()
            || r.Papers.HasIdNumber || r.PayInsurance.HasTaxCode || r.PayInsurance.HasAccountNumber
            || r.Contracts.Count + r.Pay.Count + r.Events.Count + r.Years.Count > 0;

    // Reads the entry's record; null when it is gone.
    private static async Task<MergeSide?> ReadAsync(IStaffRecordSocketClient client, MergeSide side, CancellationToken ct)
    {
        if (side.RecordId == Guid.Empty)
        {
            return side;
        }

        (OpStatus status, StaffRecordSnapshot? record) = await client.GetAsync(side.RecordId, ct).ConfigureAwait(false);
        return status == OpStatus.Ok && record is not null
            ? side with
            {
                Record = record,
                AccountId = record.AccountMemberId,
                Name = record.Personal.Name,
                EmployeeCode = record.Work.EmployeeCode,
                Position = record.Work.Position,
                Email = side.Email.Length > 0 ? side.Email : record.Personal.Email,
            }
            : null;
    }

    // Done when one entry is gone and the account, if there was one, is on the other.
    private static async Task<Guid> DoneAsync(IStaffRecordSocketClient client, MergeSide mine, MergeSide theirs, CancellationToken ct)
    {
        Guid account = mine.AccountId != Guid.Empty ? mine.AccountId : theirs.AccountId;
        StaffRecordSnapshot? first = await StillThereAsync(client, mine.RecordId, ct).ConfigureAwait(false);
        StaffRecordSnapshot? second = await StillThereAsync(client, theirs.RecordId, ct).ConfigureAwait(false);
        if ((first is null) == (second is null))
        {
            return Guid.Empty;
        }

        StaffRecordSnapshot left = first ?? second!;
        return account == Guid.Empty || left.AccountMemberId == account ? left.RecordId : Guid.Empty;
    }

    private static async Task<StaffRecordSnapshot?> StillThereAsync(IStaffRecordSocketClient client, Guid recordId, CancellationToken ct)
        => recordId == Guid.Empty ? null : (await client.GetAsync(recordId, ct).ConfigureAwait(false)).Record;
}
