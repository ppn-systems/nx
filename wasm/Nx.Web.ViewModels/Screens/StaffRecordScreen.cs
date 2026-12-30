// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// One staff record and the form of the section being changed, in memory only. A save names the version the form stands on;
/// when the record changed in between, what was typed is never lost.
/// </summary>
public sealed class StaffRecordScreen
{
    private readonly Func<IStaffRecordSocketClient?> _client;
    private readonly Func<string, bool> _can;
    private readonly LoadSequence _loads = new();
    private int _generation;

    /// <summary>Initializes the screen.</summary>
    public StaffRecordScreen(Func<IStaffRecordSocketClient?> client, Func<string, bool> can, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(can);
        ArgumentNullException.ThrowIfNull(time);
        _client = client;
        _can = can;
        this.Managers = new StaffRecordPicker(client, can, time);
    }

    /// <summary>Raised after any state change.</summary>
    public event Action? Changed;

    /// <summary>Gets the record asked for.</summary>
    public Guid RecordId { get; private set; }

    /// <summary>Gets the record, or null.</summary>
    public StaffRecordSnapshot? Record { get; private set; }

    /// <summary>Gets what the page has to show.</summary>
    public StaffRecordState State { get; private set; }

    /// <summary>Gets the localization key of why the record could not be read, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Gets the localization key of why the last save or unlinking was refused, or null.</summary>
    public string? ActionErrorKey { get; private set; }

    /// <summary>Gets the form of the personal section, or null.</summary>
    public StaffSectionForm<StaffPersonal>? Personal { get; private set; }

    /// <summary>Gets the form of the work section, or null.</summary>
    public StaffSectionForm<StaffWork>? Work { get; private set; }

    /// <summary>Gets the search that picks the direct manager.</summary>
    public StaffRecordPicker Managers { get; }

    /// <summary>Gets a value indicating whether a form is open.</summary>
    public bool IsEditing => this.Personal is not null || this.Work is not null;

    /// <summary>Gets a value indicating whether a write is in flight.</summary>
    public bool IsBusy { get; private set; }

    /// <summary>Gets a value indicating whether unlinking waits to be confirmed.</summary>
    public bool IsConfirmingUnlink { get; private set; }

    /// <summary>Gets a value indicating whether the record may be changed.</summary>
    public bool CanManage => _can(AdminPermissions.StaffRecordRead) && _can(AdminPermissions.StaffRecordManage);

    /// <summary>Reads the record; an open form is left as typed.</summary>
    public async Task LoadAsync(Guid recordId, CancellationToken ct = default)
    {
        IStaffRecordSocketClient? client = _client();
        if (client is null || !_can(AdminPermissions.StaffRecordRead))
        {
            return;
        }

        if (recordId != this.RecordId)
        {
            this.Forget();
            this.RecordId = recordId;
        }

        await _loads.RunAsync(
            static _ => { },
            k => this.ErrorKey = k,
            async ticket =>
            {
                (OpStatus status, StaffRecordSnapshot? record) = await client.GetAsync(recordId, ct).ConfigureAwait(false);
                if (!_loads.IsCurrent(ticket))
                {
                    return;
                }

                if (status == OpStatus.Ok && record is not null)
                {
                    this.Record = record;
                    this.State = StaffRecordState.Ready;
                }
                else if (status == OpStatus.NotFound)
                {
                    this.Record = null;
                    this.Personal = null;
                    this.Work = null;
                    this.State = StaffRecordState.NotFound;
                }
                else
                {
                    this.ErrorKey = ScreenErrors.ForStatus(status);
                }
            },
            ct).ConfigureAwait(false);
        if (this.Record is null && this.ErrorKey is not null && this.State == StaffRecordState.Loading)
        {
            this.State = StaffRecordState.Failed;
        }

        this.Changed?.Invoke();
    }

    /// <summary>Opens the form of the personal section.</summary>
    public void EditPersonal()
    {
        if (this.CanManage && this.Record is { } record)
        {
            this.Cancel();
            this.Personal = new StaffSectionForm<StaffPersonal>(record.Personal, record.Version);
        }
    }

    /// <summary>Opens the form of the work section.</summary>
    public void EditWork()
    {
        if (this.CanManage && this.Record is { } record)
        {
            this.Cancel();
            this.Work = new StaffSectionForm<StaffWork>(record.Work, record.Version);
        }
    }

    /// <summary>Closes the form.</summary>
    public void Cancel()
    {
        this.Personal = null;
        this.Work = null;
        this.ActionErrorKey = null;
        this.Managers.Close();
    }

    /// <summary>Saves the open form.</summary>
    public Task SaveAsync(CancellationToken ct = default)
    {
        if (this.Personal is { } personal)
        {
            if (personal.Draft.Name.Trim().Length == 0)
            {
                this.ActionErrorKey = "Staff_Error_Name";
                return Task.CompletedTask;
            }

            return this.SaveAsync(
                personal,
                static r => r.Personal,
                Clean,
                static (client, id, version, value, token) => client.SavePersonalAsync(id, version, value, token),
                RefusalOfPersonal,
                ct);
        }

        return this.Work is { } work
            ? this.SaveAsync(
                work,
                static r => r.Work,
                Clean,
                static (client, id, version, value, token) => client.SaveWorkAsync(id, version, value, token),
                RefusalOfWork,
                ct)
            : Task.CompletedTask;
    }

    /// <summary>Asks before unlinking.</summary>
    public void AskUnlink()
    {
        if (this.CanManage && this.Record is { } record && record.AccountMemberId != Guid.Empty)
        {
            this.ActionErrorKey = null;
            this.IsConfirmingUnlink = true;
        }
    }

    /// <summary>Closes the question.</summary>
    public void CancelUnlink()
    {
        this.IsConfirmingUnlink = false;
        this.ActionErrorKey = null;
    }

    /// <summary>Unlinks the account; record and account both stay.</summary>
    public async Task<bool> UnlinkAsync(CancellationToken ct = default)
    {
        IStaffRecordSocketClient? client = _client();
        if (client is null || !this.IsConfirmingUnlink || this.IsBusy || !this.CanManage || this.Record is not { } record)
        {
            return false;
        }

        int generation = _generation;
        Guid account = record.AccountMemberId;
        this.IsBusy = true;
        this.ActionErrorKey = null;
        try
        {
            OpStatus status = await client.SetAccountAsync(record.RecordId, record.Version, Guid.Empty, ct).ConfigureAwait(false);
            if (status == OpStatus.Stale)
            {
                (OpStatus read, StaffRecordSnapshot? present) = await client.GetAsync(record.RecordId, ct).ConfigureAwait(false);
                if (generation != _generation)
                {
                    return false;
                }

                if (read == OpStatus.Ok && present is not null)
                {
                    this.Record = present;
                    status = present.AccountMemberId == Guid.Empty ? OpStatus.Ok
                        : present.AccountMemberId == account
                            ? await client.SetAccountAsync(record.RecordId, present.Version, Guid.Empty, ct).ConfigureAwait(false)
                            : OpStatus.Stale;
                }
            }

            if (generation != _generation)
            {
                return false;
            }

            if (status != OpStatus.Ok)
            {
                this.ActionErrorKey = status == OpStatus.Conflict ? "Staff_Error_HoldUnlink" : ScreenErrors.ForStatus(status);
                return false;
            }

            this.IsConfirmingUnlink = false;
            await this.LoadAsync(record.RecordId, ct).ConfigureAwait(false);
            return true;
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
            if (generation == _generation)
            {
                this.IsBusy = false;
                this.Changed?.Invoke();
            }
        }
    }

    /// <summary>Drops everything from memory; an answer on its way brings nothing back.</summary>
    public void Forget()
    {
        _generation++;
        _ = _loads.Begin();
        this.RecordId = Guid.Empty;
        this.Record = null;
        this.State = StaffRecordState.Loading;
        this.ErrorKey = null;
        this.IsBusy = false;
        this.IsConfirmingUnlink = false;
        this.Cancel();
    }

    private async Task SaveAsync<T>(
        StaffSectionForm<T> form,
        Func<StaffRecordSnapshot, T> section,
        Func<T, T> clean,
        Func<IStaffRecordSocketClient, Guid, long, T, CancellationToken, Task<OpStatus>> send,
        Func<OpStatus, T, T, string> refusal,
        CancellationToken ct)
        where T : class
    {
        IStaffRecordSocketClient? client = _client();
        if (client is null || this.IsBusy || !this.CanManage || this.Record is not { } record)
        {
            return;
        }

        int generation = _generation;
        Guid id = record.RecordId;
        T typed = clean(form.Draft);
        this.IsBusy = true;
        this.ActionErrorKey = null;
        this.Changed?.Invoke();
        try
        {
            OpStatus status = await send(client, id, form.Version, typed, ct).ConfigureAwait(false);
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
                T stored = clean(section(present));
                if (stored.Equals(typed))
                {
                    // It is there: the answer of an earlier save was lost.
                    status = OpStatus.Ok;
                }
                else if (attempt == 0 && stored.Equals(clean(form.Opened)))
                {
                    // Another part of the record changed: once more, on the new version.
                    form.Version = present.Version;
                    status = await send(client, id, form.Version, typed, ct).ConfigureAwait(false);
                }
                else
                {
                    form.Present = section(present);
                    form.Opened = section(present);
                    form.Version = present.Version;
                    break;
                }
            }

            if (generation != _generation)
            {
                return;
            }

            if (status != OpStatus.Ok)
            {
                this.ActionErrorKey = refusal(status, clean(form.Opened), typed);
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
            if (generation == _generation)
            {
                this.IsBusy = false;
                this.Changed?.Invoke();
            }
        }
    }

    private static StaffPersonal Clean(StaffPersonal p) => p with
    {
        Name = p.Name.Trim(),
        Nationality = p.Nationality.Trim(),
        Residence = p.Residence.Trim(),
        Phone = p.Phone.Trim(),
        EmergencyName = p.EmergencyName.Trim(),
        EmergencyRelation = p.EmergencyRelation.Trim(),
        EmergencyPhone = p.EmergencyPhone.Trim(),
    };

    // The manager's name is read only: it says nothing about what is stored.
    private static StaffWork Clean(StaffWork w) => w with
    {
        EmployeeCode = w.EmployeeCode.Trim(),
        Position = w.Position.Trim(),
        Department = w.Department.Trim(),
        Qualification = w.Qualification.Trim(),
        SkillGrade = w.SkillGrade.Trim(),
        ManagerName = string.Empty,
    };

    private static string RefusalOfPersonal(OpStatus status, StaffPersonal stored, StaffPersonal typed)
    {
        bool emptied = new[]
            {
                (stored.Nationality, typed.Nationality), (stored.Residence, typed.Residence), (stored.Phone, typed.Phone),
                (stored.EmergencyName, typed.EmergencyName), (stored.EmergencyRelation, typed.EmergencyRelation),
                (stored.EmergencyPhone, typed.EmergencyPhone),
            }.Any(static f => Emptied(f.Item1, f.Item2))
            || (stored.BirthDate != 0 && typed.BirthDate == 0)
            || (stored.Gender != MemberGender.Unspecified && typed.Gender == MemberGender.Unspecified);
        return Refusal(status, codeChanged: false, emptied);
    }

    private static string RefusalOfWork(OpStatus status, StaffWork stored, StaffWork typed)
    {
        bool emptied = new[]
            {
                (stored.EmployeeCode, typed.EmployeeCode), (stored.Position, typed.Position), (stored.Department, typed.Department),
                (stored.Qualification, typed.Qualification), (stored.SkillGrade, typed.SkillGrade),
            }.Any(static f => Emptied(f.Item1, f.Item2))
            || (stored.StartDate != 0 && typed.StartDate == 0)
            || (stored.ManagerRecordId != Guid.Empty && typed.ManagerRecordId == Guid.Empty);
        bool codeChanged = typed.EmployeeCode.Length > 0 && !string.Equals(stored.EmployeeCode, typed.EmployeeCode, StringComparison.Ordinal);
        return Refusal(status, codeChanged, emptied);
    }

    private static bool Emptied(string stored, string typed) => stored.Length > 0 && typed.Length == 0;

    private static string Refusal(OpStatus status, bool codeChanged, bool emptied)
        => status == OpStatus.Conflict && codeChanged && emptied ? "Staff_Error_CodeOrHold"
            : status == OpStatus.Conflict && codeChanged ? "Staff_Error_CodeTaken"
            : status == OpStatus.Conflict && emptied ? "Staff_Error_Hold"
            : status == OpStatus.Stale ? "Staff_Error_Stale"
            : status == OpStatus.NotFound ? "Staff_Error_SaveGone"
            : ScreenErrors.ForStatus(status);
}
