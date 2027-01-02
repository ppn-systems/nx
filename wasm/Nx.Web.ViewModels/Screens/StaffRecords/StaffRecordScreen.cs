// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.StaffRecords;
using Nx.Web.ViewModels.Screens.People;
using Nx.Web.ViewModels.Screens.StaffRecords.RecordFiles;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens.StaffRecords;

/// <summary>
/// One staff record and the form of the section being changed, in memory only. A save names the version the form stands on;
/// when the record changed in between, what was typed is never lost.
/// </summary>
public sealed partial class StaffRecordScreen
{
    private readonly Func<IStaffRecordSocketClient?> _client;
    private readonly Func<string, bool> _can;
    private readonly Func<bool> _isAdmin;
    private readonly Action? _written;
    private readonly TimeProvider _time;
    private readonly LoadSequence _loads = new();
    private (Guid AccountId, Guid NewRecordId)? _manager;
    private Guid _newRecordId;
    private int _generation;

    /// <summary>Initializes the screen.</summary>
    /// <param name="client">Accessor of the live client.</param>
    /// <param name="can">Permission check of the signed-in member.</param>
    /// <param name="isAdmin">Whether the member is an administrator of the organization.</param>
    /// <param name="time">Time source.</param>
    /// <param name="written">Called after a write that can change what is due.</param>
    public StaffRecordScreen(Func<IStaffRecordSocketClient?> client, Func<string, bool> can, Func<bool> isAdmin, TimeProvider time, Action? written = null)
    {
        ArgumentNullException.ThrowIfNull(isAdmin);
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(can);
        ArgumentNullException.ThrowIfNull(time);
        _client = client;
        _can = can;
        _isAdmin = isAdmin;
        _time = time;
        _written = written;
        this.Managers = new PeopleListScreen(client, can, time);
    }

    /// <summary>Raised after any state change.</summary>
    public event Action? Changed;

    /// <summary>Gets or sets the files of the record, which go and follow the rights with it.</summary>
    public StaffFilesScreen? Files { get; set; }

    /// <summary>Gets the record asked for.</summary>
    public Guid RecordId { get; private set; }

    /// <summary>Gets the account the page was opened for, or empty.</summary>
    public Guid AccountId { get; private set; }

    /// <summary>Gets the record of the account the page was opened for, when it has one already; else empty.</summary>
    public Guid Redirect { get; private set; }

    /// <summary>Gets the e-mail of the person's account, or empty when there is none or the caller does not see it.</summary>
    public string AccountEmail { get; private set; } = string.Empty;

    /// <summary>Gets the record, or null. For an account that has none, one with an empty id and nothing filled in.</summary>
    public StaffRecordSnapshot? Record { get; private set; }

    /// <summary>Gets what the page has to show.</summary>
    public StaffRecordState State { get; private set; }

    /// <summary>Gets the localization key of why the record could not be read, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Gets the localization key of why the last save or unlinking was refused, or null.</summary>
    public string? ActionErrorKey
    {
        get;
        private set
        {
            field = value;
            _faultyField = null;
            this.IsSignInWithdrawn = false;
        }
    }

    /// <summary>Gets a value indicating whether the refusal is that the sign-in form went because the right to give one did.</summary>
    public bool IsSignInWithdrawn { get; private set; }

    /// <summary>Gets the form of the personal section, or null.</summary>
    public StaffSectionForm<StaffPersonal>? Personal { get; private set; }

    /// <summary>Gets the form of the work section, or null.</summary>
    public StaffSectionForm<StaffWork>? Work { get; private set; }

    /// <summary>Gets the search that picks the direct manager.</summary>
    public PeopleListScreen Managers { get; }

    /// <summary>Gets a value indicating whether the manager is being picked.</summary>
    public bool IsPickingManager { get; private set; }

    /// <summary>Gets the form that gives a sign-in, or null.</summary>
    public GiveSignInForm? SignIn { get; private set; }

    /// <summary>Gets a value indicating whether the account just shown was made by an earlier send of this page.</summary>
    public bool FirstPasswordCounts { get; private set; }

    /// <summary>Gets a value indicating whether a form is open.</summary>
    public bool IsEditing => this.Personal is not null || this.Work is not null || this.SignIn is not null
        || this.Papers is not null || this.PayInsurance is not null || this.Leaving is not null || this.Row is not null;

    /// <summary>Gets a value indicating whether a question about deleting waits for an answer.</summary>
    public bool IsAsking => this.RowDeletion is not null || this.IsConfirmingDelete;

    /// <summary>Gets a value indicating whether a sign-in may be given: a record without an account, and both rights.</summary>
    public bool CanGiveSignIn => this.CanManage && _can(AdminPermissions.MemberCreate) && _isAdmin()
        && this.Record is { } record && record.RecordId != Guid.Empty && record.AccountMemberId == Guid.Empty;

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

        int generation = _generation;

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
                    if (record.AccountMemberId == Guid.Empty)
                    {
                        this.AccountEmail = string.Empty;
                        this.AccountLocked = null;
                    }

                    // An opened value belongs to what was there when it was asked for.
                    if (record.Protection != StaffProtectionState.Available || (_revealed is { } shown && shown.Version != record.Version))
                    {
                        this.Hide();
                    }
                }
                else if (status == OpStatus.NotFound)
                {
                    this.Record = null;
                    this.Cancel();
                    this.Hide();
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
        if (generation == _generation && this.Record is { } shown && shown.AccountMemberId != Guid.Empty)
        {
            await this.LoadAccountEmailAsync(client, recordId, generation, ct).ConfigureAwait(false);
        }

        if (generation == _generation)
        {
            await this.LoadRetentionAsync(ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Reads the person of an account. One who has a record is named in <see cref="Redirect"/>; one without is shown with
    /// nothing filled in, and no record is made by looking.
    /// </summary>
    public async Task LoadAccountAsync(Guid accountId, CancellationToken ct = default)
    {
        IStaffRecordSocketClient? client = _client();
        if (client is null || !_can(AdminPermissions.StaffRecordRead))
        {
            return;
        }

        if (accountId != this.AccountId)
        {
            this.Forget();
            this.AccountId = accountId;
        }
        else if (this.Record is { } made && made.RecordId != Guid.Empty)
        {
            await this.LoadAsync(made.RecordId, ct).ConfigureAwait(false);
            return;
        }

        await _loads.RunAsync(
            static _ => { },
            k => this.ErrorKey = k,
            async ticket =>
            {
                (OpStatus status, PeoplePage? page) = await client
                    .ListPeopleAsync(new PeopleQuery(AccountMemberId: accountId), ct).ConfigureAwait(false);
                if (!_loads.IsCurrent(ticket))
                {
                    return;
                }

                if (status != OpStatus.Ok || page is null)
                {
                    this.ErrorKey = ScreenErrors.ForStatus(status);
                }
                else if (page.People.Count == 0)
                {
                    this.Record = null;
                    this.Cancel();
                    this.State = StaffRecordState.NotFound;
                }
                else if (page.People[0] is { } row && row.RecordId != Guid.Empty)
                {
                    this.Redirect = row.RecordId;
                }
                else
                {
                    PersonRow person = page.People[0];
                    this.Record = WithoutRecord(person, page.Protection);
                    this.AccountEmail = person.AccountEmail;
                    this.AccountLocked = Locked(person);
                    this.State = StaffRecordState.Ready;
                }
            },
            ct).ConfigureAwait(false);
        if (this.Record is null && this.ErrorKey is not null && this.State == StaffRecordState.Loading)
        {
            this.State = StaffRecordState.Failed;
        }

        this.Changed?.Invoke();
    }

    /// <summary>Opens the search for a direct manager.</summary>
    public Task OpenManagersAsync(CancellationToken ct = default)
    {
        this.IsPickingManager = true;
        this.Managers.Clear();
        return this.Managers.ShowAsync(new StaffListFilter(StaffEmploymentFilter.All), ct);
    }

    /// <summary>Closes the search.</summary>
    public void CloseManagers()
    {
        this.IsPickingManager = false;
        this.Managers.Clear();
    }

    /// <summary>Returns whether <paramref name="row"/> is the person shown, who is nobody's own manager.</summary>
    public bool IsShown(PersonRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return this.Record is { } record
            && ((row.RecordId != Guid.Empty && row.RecordId == record.RecordId)
                || (row.AccountMemberId != Guid.Empty && row.AccountMemberId == record.AccountMemberId));
    }

    /// <summary>
    /// Puts <paramref name="row"/> into the work form as the direct manager. A person without a record gets one when the
    /// form is saved, and not before.
    /// </summary>
    public void PickManager(PersonRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (this.Work is not { } form || this.IsShown(row))
        {
            return;
        }

        Guid id = row.RecordId;
        _manager = null;
        if (id == Guid.Empty)
        {
            id = Guid.CreateVersion7();
            _manager = (row.AccountMemberId, id);
        }

        form.Draft = form.Draft with { ManagerRecordId = id, ManagerName = row.Name };
        this.CloseManagers();
    }

    /// <summary>Opens the form that gives a sign-in, with the name and the contact e-mail of the record.</summary>
    public void OpenSignIn()
    {
        if (this.CanGiveSignIn && this.Record is { } record)
        {
            this.Open();
            this.FirstPasswordCounts = false;
            this.SignIn = new GiveSignInForm { Name = record.Personal.Name, Email = record.Personal.Email };
            this.Changed?.Invoke();
        }
    }

    /// <summary>
    /// Gives the sign-in. For a person who has left it asks first; <paramref name="leftConfirmed"/> answers that question.
    /// </summary>
    /// <returns>True once the account is there.</returns>
    public async Task<bool> GiveSignInAsync(bool leftConfirmed = false, CancellationToken ct = default)
    {
        IStaffRecordSocketClient? client = _client();
        if (client is null || this.IsBusy || this.SignIn is not { } form || this.Record is not { } record)
        {
            return false;
        }

        form.IsConfirmingLeft = false;
        form.MinPasswordLength = 0;
        string name = form.Name.Trim();
        string email = form.Email.Trim();
        string password = form.Password;
        (form.ErrorKey, FormField faulty) = !this.CanGiveSignIn
            ? ("Person_Error_NeedsAdmin", FormField.None)
            : PersonInput.RefusalOfSignIn(name, email, password);
        form.FieldInError = faulty;
        if (form.ErrorKey is not null)
        {
            if (!this.CanGiveSignIn)
            {
                form.Password = string.Empty;
            }

            return false;
        }

        if (!leftConfirmed && StaffMarks.HasLeft(record.Leaving.Date, StaffDates.Today(_time)))
        {
            form.IsConfirmingLeft = true;
            return false;
        }

        int generation = _generation;
        this.IsBusy = true;
        form.Password = string.Empty;
        this.Changed?.Invoke();
        try
        {
            SignInGrant grant = new(
                email,
                name,
                password,
                form.MustChangePassword,
                _can(AdminPermissions.RoleRead) ? [.. form.RoleSlugs.Select(RoleGrantWire.Permanent)] : []);
            GiveSignInRequest.Outcome given = await GiveSignInRequest
                .GiveAsync(client, record.RecordId, record.Version, grant, ct).ConfigureAwait(false);
            if (generation != _generation)
            {
                return false;
            }

            if (given.ErrorKey is null)
            {
                this.SignIn = null;
                this.FirstPasswordCounts = given.FirstPasswordCounts;
            }
            else
            {
                form.ErrorKey = given.ErrorKey;
                form.FieldInError = given.Field;
                form.MinPasswordLength = given.MinPasswordLength;
            }

            // Read again, so that the next send names the version that is there.
            await this.LoadAsync(record.RecordId, ct).ConfigureAwait(false);
            return generation == _generation && given.ErrorKey is null;
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            if (generation == _generation)
            {
                form.ErrorKey = ScreenErrors.ForException(ex);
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

    /// <summary>Closes the question about a person who has left.</summary>
    public void CancelLeftQuestion()
    {
        if (this.SignIn is { } form)
        {
            form.IsConfirmingLeft = false;
        }
    }

    /// <summary>
    /// Follows the rights: an opened value goes without the right to open it, everything typed without the right to
    /// change, and the sign-in form without the right to give one.
    /// </summary>
    public void FollowRights()
    {
        if (!this.CanReveal)
        {
            this.Hide();
        }

        if (this.SignIn is not null && !this.CanGiveSignIn)
        {
            // The form and its password go, and the tab says why.
            this.Close();
            this.ActionErrorKey = "Person_Error_NeedsAdmin";
            this.IsSignInWithdrawn = true;
            this.Changed?.Invoke();
        }
        else if (this.SignIn is null && !this.CanManage && (this.IsEditing || this.IsAsking))
        {
            this.Cancel();
        }

        if (!this.CanDelete)
        {
            this.IsConfirmingDelete = false;
        }

        _ = this.Files?.FollowRightsAsync();
    }

    /// <summary>Opens the form of the personal section.</summary>
    public void EditPersonal()
    {
        if (this.CanManage && this.Record is { } record)
        {
            this.Open();
            this.Personal = new StaffSectionForm<StaffPersonal>(record.Personal, record.Version);
            this.Changed?.Invoke();
        }
    }

    /// <summary>Opens the form of the work section.</summary>
    public void EditWork()
    {
        if (this.CanManage && this.Record is { } record)
        {
            this.Open();
            this.Work = new StaffSectionForm<StaffWork>(record.Work, record.Version);
            this.Changed?.Invoke();
        }
    }

    /// <summary>Closes the form or the question.</summary>
    public void Cancel()
    {
        this.Close();
        this.Changed?.Invoke();
    }

    private void Close()
    {
        this.Personal = null;
        this.Work = null;
        if (this.SignIn is { } signIn)
        {
            signIn.Password = string.Empty;
        }

        this.SignIn = null;
        this.Papers = null;
        this.IdNumber?.Empty();
        this.IdNumber = null;
        this.PayInsurance = null;
        this.TaxCode?.Empty();
        this.TaxCode = null;
        this.AccountNumber?.Empty();
        this.AccountNumber = null;
        this.Leaving = null;
        (this.Row as StaffPayForm)?.Salary.Empty();
        this.Row = null;
        this.RowDeletion = null;
        this.IsConfirmingDelete = false;
        _manager = null;
        this.ActionErrorKey = null;
        this.CloseManagers();
    }

    // Whatever opens takes the place of what was open, and an opened value goes.
    private void Open()
    {
        this.Close();
        this.Hide();
        this.OffersEmptyContacts = false;
    }

    /// <summary>Saves the open form of a section.</summary>
    public Task SaveAsync(CancellationToken ct = default)
    {
        if (this.Personal is { } personal)
        {
            if (personal.Draft.Name.Trim().Length == 0)
            {
                this.Refuse("Staff_Error_Name", static () => "sp-name");
                return Task.CompletedTask;
            }

            string contact = personal.Draft.Email.Trim();
            if (contact.Length > 0 && !PersonInput.IsEmail(contact))
            {
                this.Refuse("Person_Error_Email", static () => "sp-email");
                return Task.CompletedTask;
            }

            StaffPersonal typed = Clean(personal.Draft);
            return this.SaveSectionAsync(
                personal,
                static r => r.Personal,
                Clean,
                typed,
                repeats: true,
                (client, id, version, token) => client.SavePersonalAsync(id, version, typed, token),
                RefusalOfPersonal,
                ct);
        }

        return this.Work is { } work ? this.SaveWorkAsync(work, ct)
            : this.Papers is not null ? this.SavePapersAsync(ct)
            : this.PayInsurance is not null ? this.SavePayInsuranceAsync(ct)
            : this.SaveLeavingAsync(ct);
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
        this.Hide();
        _generation++;
        _ = _loads.Begin();
        this.RecordId = Guid.Empty;
        this.AccountId = Guid.Empty;
        this.Redirect = Guid.Empty;
        this.AccountEmail = string.Empty;
        this.AccountLocked = null;
        this.RetentionMonths = null;
        this.OffersEmptyContacts = false;
        this.FirstPasswordCounts = false;
        _newRecordId = Guid.Empty;
        this.Record = null;
        this.State = StaffRecordState.Loading;
        this.ErrorKey = null;
        this.IsBusy = false;
        this.IsConfirmingUnlink = false;
        this.LockErrorKey = null;
        this.Close();
        this.Files?.Forget();
    }

    /// <summary>
    /// Returns the id of the record shown, making the record of an account that has none. The next call uses the same one.
    /// </summary>
    public async Task<(Guid RecordId, string? ErrorKey)> EnsureStoredAsync(CancellationToken ct = default)
    {
        if (_client() is not { } client || !this.CanManage || this.Record is not { } record)
        {
            return (Guid.Empty, ScreenErrors.Network);
        }

        if (record.RecordId != Guid.Empty)
        {
            return (record.RecordId, null);
        }

        if (await this.EnsureShownAsync(client, record, _generation, ct).ConfigureAwait(false) is not { } made)
        {
            string key = this.ActionErrorKey ?? ScreenErrors.Network;
            this.ActionErrorKey = null;
            return (Guid.Empty, key);
        }

        this.Changed?.Invoke();
        return (made.RecordId, null);
    }

    // The manager's record is made as part of saving the work section, before it is sent.
    private Task<bool> SaveWorkAsync(StaffSectionForm<StaffWork> work, CancellationToken ct)
        => this.SaveSectionAsync(
            work,
            static r => r.Work,
            Clean,
            typed: null,
            repeats: true,
            (client, id, version, token) => client.SaveWorkAsync(id, version, Clean(work.Draft), token),
            RefusalOfWork,
            ct);

    // Saves one section on the version its form stands on. A save that sets or clears a protected value, or removes
    // what is stored, does not repeat: the portal cannot see whether the value changed meanwhile.
    private async Task<bool> SaveSectionAsync<T>(
        StaffSectionForm<T> form,
        Func<StaffRecordSnapshot, T> section,
        Func<T, T> clean,
        T? typed,
        bool repeats,
        Func<IStaffRecordSocketClient, Guid, long, CancellationToken, Task<OpStatus>> send,
        Func<OpStatus, T, T, (string Key, string? FieldId)> refusal,
        CancellationToken ct)
        where T : class
    {
        IStaffRecordSocketClient? client = _client();
        if (client is null || this.IsBusy || !this.CanManage || this.Record is not { } record)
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
            if (form is StaffSectionForm<StaffWork> work && !await this.EnsureManagerAsync(client, work, generation, ct).ConfigureAwait(false))
            {
                return false;
            }

            // The work section is read after the manager has a record.
            typed ??= clean(form.Draft);
            OpStatus status;
            if (id != Guid.Empty)
            {
                status = await send(client, id, form.Version, ct).ConfigureAwait(false);
            }
            else
            {
                if (await this.EnsureShownAsync(client, record, generation, ct).ConfigureAwait(false) is not { } present)
                {
                    return false;
                }

                id = present.RecordId;
                T there = clean(section(present));
                if (repeats && there.Equals(typed))
                {
                    status = OpStatus.Ok;
                }
                else if (there.Equals(clean(form.Opened)))
                {
                    form.Opened = section(present);
                    form.Version = present.Version;
                    status = await send(client, id, form.Version, ct).ConfigureAwait(false);
                }
                else
                {
                    // Somebody else made the record and filled it in meanwhile: nothing of theirs is overwritten.
                    form.Present = section(present);
                    form.Opened = section(present);
                    form.Version = present.Version;
                    this.ActionErrorKey = "Staff_Error_Stale";
                    return false;
                }
            }

            for (int attempt = 0; status == OpStatus.Stale && generation == _generation; attempt++)
            {
                (OpStatus read, StaffRecordSnapshot? present) = await client.GetAsync(id, ct).ConfigureAwait(false);
                if (generation != _generation)
                {
                    return false;
                }

                if (read != OpStatus.Ok || present is null)
                {
                    status = read == OpStatus.Ok ? OpStatus.Fault : read;
                    break;
                }

                this.Record = present;
                T stored = clean(section(present));
                if (repeats && stored.Equals(typed))
                {
                    // It is there: the answer of an earlier save was lost.
                    status = OpStatus.Ok;
                }
                else if (repeats && attempt == 0 && stored.Equals(clean(form.Opened)))
                {
                    // Another part of the record changed: once more, on the new version.
                    form.Version = present.Version;
                    status = await send(client, id, form.Version, ct).ConfigureAwait(false);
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
                return false;
            }

            if (status != OpStatus.Ok)
            {
                (string key, string? fieldId) = refusal(status, clean(form.Opened), typed);
                this.Refuse(key, () => fieldId);
                return false;
            }

            this.Cancel();
            await this.LoadAsync(id, ct).ConfigureAwait(false);
            return generation == _generation;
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

    // The first save of an account without a record makes one; looking and cancelling never do.
    private async Task<StaffRecordSnapshot?> EnsureShownAsync(
        IStaffRecordSocketClient client,
        StaffRecordSnapshot record,
        int generation,
        CancellationToken ct)
    {
        if (_newRecordId == Guid.Empty)
        {
            _newRecordId = Guid.CreateVersion7();
        }

        (OpStatus ensured, Guid made) = await client.EnsureRecordAsync(record.AccountMemberId, _newRecordId, ct).ConfigureAwait(false);
        if (generation != _generation)
        {
            return null;
        }

        (OpStatus read, StaffRecordSnapshot? present) = ensured == OpStatus.Ok
            ? await client.GetAsync(made, ct).ConfigureAwait(false)
            : (ensured, null);
        if (generation != _generation)
        {
            return null;
        }

        if (read != OpStatus.Ok || present is null)
        {
            this.ActionErrorKey = ScreenErrors.ForStatus(read == OpStatus.Ok ? OpStatus.Fault : read);
            return null;
        }

        this.RecordId = made;
        this.Record = present;
        return present;
    }

    // The manager picked from somebody without a record gets one now, as part of saving the form.
    private async Task<bool> EnsureManagerAsync(
        IStaffRecordSocketClient client,
        StaffSectionForm<StaffWork> form,
        int generation,
        CancellationToken ct)
    {
        if (_manager is not { } manager || form.Draft.ManagerRecordId != manager.NewRecordId)
        {
            return true;
        }

        (OpStatus status, Guid record) = await client.EnsureRecordAsync(manager.AccountId, manager.NewRecordId, ct).ConfigureAwait(false);
        if (generation != _generation)
        {
            return false;
        }

        if (status != OpStatus.Ok)
        {
            this.ActionErrorKey = ScreenErrors.ForStatus(status);
            return false;
        }

        form.Draft = form.Draft with { ManagerRecordId = record };
        _manager = null;
        return true;
    }

    private async Task LoadAccountEmailAsync(IStaffRecordSocketClient client, Guid recordId, int generation, CancellationToken ct)
    {
        try
        {
            (OpStatus status, PeoplePage? page) = await client.ListPeopleAsync(new PeopleQuery(RecordId: recordId), ct).ConfigureAwait(false);
            if (generation == _generation && status == OpStatus.Ok && page is { People.Count: > 0 })
            {
                this.AccountEmail = page.People[0].AccountEmail;
                this.AccountLocked = Locked(page.People[0]);
                this.Changed?.Invoke();
            }
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            // The record is shown; only the note about the second e-mail is left out.
        }
    }

    // The server says whether an account is locked to a caller of the administrative list only.
    private static bool? Locked(PersonRow row) => row.Account is { } account ? account.Status == MemberStatus.Disabled : null;

    // An account without a record, shown as a record with nothing filled in.
    private static StaffRecordSnapshot WithoutRecord(PersonRow person, StaffProtectionState protection)
        => new(
            Guid.Empty,
            0,
            protection,
            person.AccountMemberId,
            person.AccountName.Length > 0 ? person.AccountName : person.Name,
            RemovableAsMistake: false,
            RetentionOver: false,
            new StaffPersonal(person.Name),
            new StaffPapers(default, false, 0, string.Empty, 0),
            new StaffWork(),
            new StaffPayInsurance(default, 0, false, string.Empty, false),
            new StaffLeaving(),
            [],
            [],
            [],
            [],
            Enum.GetValues<StaffMissingFields>().Aggregate(StaffMissingFields.None, static (all, one) => all | one));

    private static StaffPersonal Clean(StaffPersonal p) => p with
    {
        Name = p.Name.Trim(),
        Nationality = p.Nationality.Trim(),
        Residence = p.Residence.Trim(),
        Phone = p.Phone.Trim(),
        EmergencyName = p.EmergencyName.Trim(),
        EmergencyRelation = p.EmergencyRelation.Trim(),
        EmergencyPhone = p.EmergencyPhone.Trim(),
        Email = p.Email.Trim().ToLowerInvariant(),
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

    private static (string Key, string? FieldId) RefusalOfPersonal(OpStatus status, StaffPersonal stored, StaffPersonal typed)
    {
        bool emptied = new[]
            {
                (stored.Nationality, typed.Nationality), (stored.Residence, typed.Residence), (stored.Phone, typed.Phone),
                (stored.EmergencyName, typed.EmergencyName), (stored.EmergencyRelation, typed.EmergencyRelation),
                (stored.EmergencyPhone, typed.EmergencyPhone), (stored.Email, typed.Email),
            }.Any(static f => Emptied(f.Item1, f.Item2))
            || (stored.BirthDate != 0 && typed.BirthDate == 0)
            || (stored.Gender != MemberGender.Unspecified && typed.Gender == MemberGender.Unspecified);
        return Refusal(status, codeChanged: false, emptied);
    }

    private static (string Key, string? FieldId) RefusalOfWork(OpStatus status, StaffWork stored, StaffWork typed)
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

    private static (string Key, string? FieldId) Refusal(OpStatus status, bool codeChanged, bool emptied)
        => status == OpStatus.Conflict && codeChanged && emptied ? ("Staff_Error_CodeOrHold", null)
            : status == OpStatus.Conflict && codeChanged ? ("Staff_Error_CodeTaken", (string?)"sw-code")
            : status == OpStatus.Conflict && emptied ? ("Staff_Error_Hold", null)
            : status == OpStatus.Stale ? ("Staff_Error_Stale", null)
            : status == OpStatus.NotFound ? ("Staff_Error_SaveGone", null)
            : (ScreenErrors.ForStatus(status), null);
}
