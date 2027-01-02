// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.StaffRecords;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens.People;

/// <summary>A person the add form made, or found again after a lost answer.</summary>
/// <param name="RecordId">The record, or empty when only the account is known.</param>
/// <param name="AccountId">The account, or empty for a person who does not sign in.</param>
/// <param name="FirstPasswordCounts">An earlier send made the account, with the password typed then.</param>
public sealed record PersonAdded(Guid RecordId, Guid AccountId, bool FirstPasswordCounts);

/// <summary>
/// The form that adds a person: without a password a person who does not sign in, with one an account. Once a password
/// was sent, or taken away, an empty field sends nothing until the choice is dropped on purpose. The record id is made
/// once and what was sent is remembered, so that a repeat makes no second person.
/// </summary>
public sealed class PersonAddForm
{
    private readonly Func<IStaffRecordSocketClient?> _people;
    private readonly Func<IMemberSocketClient?> _members;
    private readonly Func<string, bool> _can;
    private readonly Func<bool> _isAdmin;
    private readonly List<(string Name, string Email)> _recordSent = [];
    private (string Name, string Email)? _accountSent;
    private Guid _recordId;
    private int _generation;
    private string _name = string.Empty;

    private bool _passwordSent;

    /// <summary>Initializes a closed form.</summary>
    public PersonAddForm(
        Func<IStaffRecordSocketClient?> people,
        Func<IMemberSocketClient?> members,
        Func<string, bool> can,
        Func<bool> isAdmin)
    {
        ArgumentNullException.ThrowIfNull(people);
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(can);
        ArgumentNullException.ThrowIfNull(isAdmin);
        _people = people;
        _members = members;
        _can = can;
        _isAdmin = isAdmin;
    }

    /// <summary>Gets a value indicating whether the form is open.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>Gets or sets the name; a change forgets what was found for the old one.</summary>
    public string Name
    {
        get => _name;
        set
        {
            string name = value ?? string.Empty;
            if (name == _name)
            {
                return;
            }

            _name = name;
            this.Matches = [];
            this.MayCreate = false;
        }
    }

    /// <summary>Gets or sets the e-mail.</summary>
    public string Email { get; set; } = string.Empty;

    /// <summary>Gets or sets the password; never trimmed, and emptied before it is sent.</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the person must change the password.</summary>
    public bool MustChangePassword { get; set; } = true;

    /// <summary>Gets the chosen roles.</summary>
    public HashSet<string> RoleSlugs { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets a value indicating whether the caller may make an account from this form.</summary>
    public bool CanSignIn => _can(AdminPermissions.MemberCreate) && _isAdmin();

    /// <summary>Gets a value indicating whether the person is to sign in: the switch of the form.</summary>
    public bool ChoseSignIn { get; private set; }

    /// <summary>Gets the people of this name who are there already, those who left included.</summary>
    public IReadOnlyList<PersonRow> Matches { get; private set; } = [];

    /// <summary>Gets a value indicating whether there are more such people than shown.</summary>
    public bool HasMoreMatches { get; private set; }

    /// <summary>Gets a value indicating whether the matches were shown and the next submit adds.</summary>
    public bool MayCreate { get; private set; }

    /// <summary>Gets a value indicating whether a request is in flight.</summary>
    public bool IsBusy { get; private set; }

    /// <summary>Gets the localization key of why the last submit failed, or null.</summary>
    public string? ErrorKey
    {
        get;
        private set
        {
            field = value;
            this.FieldInError = FormField.None;
        }
    }

    /// <summary>Gets the field <see cref="ErrorKey"/> is about.</summary>
    public FormField FieldInError { get; private set; }

    /// <summary>Gets the length the last refused password needed, or <c>0</c>.</summary>
    public int MinPasswordLength { get; private set; }

    /// <summary>Opens an empty form.</summary>
    public void Open()
    {
        if (!AdminRights.CanManageStaffRecords(_can))
        {
            return;
        }

        this.Close();
        _recordId = Guid.CreateVersion7();
        _ = this.RoleSlugs.Add("member");
        this.IsOpen = true;
    }

    /// <summary>Closes the form and drops what it holds, the password included.</summary>
    public void Close()
    {
        _generation++;
        this.IsOpen = false;
        this.IsBusy = false;
        this.Matches = [];
        this.HasMoreMatches = false;
        this.MayCreate = false;
        this.ErrorKey = null;
        this.MinPasswordLength = 0;
        this.Email = string.Empty;
        this.Password = string.Empty;
        this.MustChangePassword = true;
        this.ChoseSignIn = false;
        this.RoleSlugs.Clear();
        _name = string.Empty;
        _recordId = Guid.Empty;
        _recordSent.Clear();
        _accountSent = null;
        _passwordSent = false;
    }

    /// <summary>Follows the rights: a password that may not be used any more goes, and the choice stays.</summary>
    public void FollowRights()
    {
        if (this.IsOpen && !this.CanSignIn && this.Password.Length > 0)
        {
            this.Password = string.Empty;
            this.ChoseSignIn = true;
            this.ErrorKey = "Person_Error_NeedsAdmin";
        }
    }

    /// <summary>Turns the sign-in on or off. Off, neither the address nor the password is sent.</summary>
    public void SetSignIn(bool on)
    {
        if (on)
        {
            this.ChoseSignIn = this.CanSignIn;
            return;
        }

        this.DropSignIn();
    }

    /// <summary>Drops the choice of a sign-in, on purpose, with what was typed into the fields it takes away.</summary>
    public void DropSignIn()
    {
        this.ChoseSignIn = false;
        this.Email = string.Empty;
        this.Password = string.Empty;
        this.ErrorKey = null;
    }

    /// <summary>
    /// Searches for the name first and adds when nobody has it; otherwise the second submit adds.
    /// </summary>
    /// <returns>The person once there; null while the form stays open.</returns>
    public async Task<PersonAdded?> SubmitAsync(CancellationToken ct = default)
    {
        this.FollowRights();
        IStaffRecordSocketClient? client = _people();
        string name = this.Name.Trim();
        string email = this.Email.Trim();
        string password = this.Password;
        if (!this.IsOpen || this.IsBusy || client is null || !AdminRights.CanManageStaffRecords(_can))
        {
            return null;
        }

        this.MinPasswordLength = 0;
        (this.ErrorKey, FormField faulty) = this.Refusal(name, email, password);
        this.FieldInError = faulty;
        if (this.ErrorKey is not null)
        {
            return null;
        }

        int generation = _generation;
        this.IsBusy = true;
        _passwordSent |= password.Length > 0;
        try
        {
            PersonAdded? added = await this.SendAsync(client, name, email, password, generation, ct).ConfigureAwait(false);
            if (generation != _generation || added is null)
            {
                return null;
            }

            this.Close();
            return added;
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            if (generation == _generation)
            {
                this.MayCreate = false;
                this.ErrorKey = ScreenErrors.ForException(ex);
            }

            return null;
        }
        finally
        {
            if (generation == _generation)
            {
                this.IsBusy = false;
            }
        }
    }

    private (string? Key, FormField Field) Refusal(string name, string email, string password)
        => password.Length > 0 ? PersonInput.RefusalOfSignIn(name, email, password)
            : this.ChoseSignIn ? !this.CanSignIn ? ("Person_Error_NeedsAdmin", FormField.None)
                : (_passwordSent ? "Person_Error_PasswordAgain" : "Person_Error_NoPassword", FormField.Password)
            : name.Length == 0 ? ("Staff_Error_Name", FormField.Name)
            : email.Length > 0 && !PersonInput.IsEmail(email) ? ("Person_Error_Email", FormField.Email)
            : (null, FormField.None);

    private async Task<PersonAdded?> SendAsync(
        IStaffRecordSocketClient client,
        string name,
        string email,
        string password,
        int generation,
        CancellationToken ct)
    {
        if (_accountSent is { } account)
        {
            if (_can(AdminPermissions.MemberRead))
            {
                (OpStatus looked, PeoplePage? page) = await client
                    .ListPeopleAsync(new PeopleQuery(account.Email), ct).ConfigureAwait(false);
                if (generation != _generation)
                {
                    return null;
                }

                if (looked != OpStatus.Ok || page is null)
                {
                    this.ErrorKey = ScreenErrors.ForStatus(looked);
                    return null;
                }

                PersonRow? made = page.People.FirstOrDefault(
                    p => string.Equals(p.AccountEmail, account.Email, StringComparison.OrdinalIgnoreCase));
                if (made is not null)
                {
                    return await this.CorrectAccountAsync(made, account, name, email, password, generation, ct).ConfigureAwait(false);
                }

                _accountSent = null;
                this.MayCreate = false;
            }
            else if (password.Length == 0 || !string.Equals(email, account.Email, StringComparison.OrdinalIgnoreCase))
            {
                this.ErrorKey = "Person_Error_MaybeAdded";
                return null;
            }
        }
        else if (_recordSent.Count > 0)
        {
            (OpStatus read, StaffRecordSnapshot? record) = await client.GetAsync(_recordId, ct).ConfigureAwait(false);
            if (generation != _generation)
            {
                return null;
            }

            if (read == OpStatus.Ok && record is not null)
            {
                return await this.FinishRecordAsync(client, record, name, email, password, generation, ct).ConfigureAwait(false);
            }

            if (read != OpStatus.NotFound)
            {
                this.ErrorKey = ScreenErrors.ForStatus(read);
                return null;
            }

            _recordSent.Clear();
            this.MayCreate = false;
        }

        if (!this.MayCreate && !await this.SearchAsync(client, name, generation, ct).ConfigureAwait(false))
        {
            return null;
        }

        return password.Length > 0
            ? await this.ProvisionAsync(name, email, password, generation, ct).ConfigureAwait(false)
            : await this.CreateAsync(client, name, email, generation, ct).ConfigureAwait(false);
    }

    // True when nobody of this name is there and the send may go on.
    private async Task<bool> SearchAsync(IStaffRecordSocketClient client, string name, int generation, CancellationToken ct)
    {
        (OpStatus status, PeoplePage? page) = await client.ListPeopleAsync(new PeopleQuery(name), ct).ConfigureAwait(false);
        if (generation != _generation || name != this.Name.Trim())
        {
            return false;
        }

        if (status != OpStatus.Ok || page is null)
        {
            this.ErrorKey = ScreenErrors.ForStatus(status);
            return false;
        }

        this.Matches = [.. page.People.Where(p => p.RecordId == Guid.Empty || p.RecordId != _recordId)];
        this.HasMoreMatches = page.Next is not null;
        this.MayCreate = true;
        return this.Matches.Count == 0;
    }

    private async Task<PersonAdded?> ProvisionAsync(string name, string email, string password, int generation, CancellationToken ct)
    {
        IMemberSocketClient? members = _members();
        if (members is null)
        {
            this.ErrorKey = ScreenErrors.Network;
            return null;
        }

        bool repeated = _accountSent is not null;
        _accountSent = (name, email);
        this.ChoseSignIn = true;
        this.Password = string.Empty;
        (OpStatus status, Guid memberId, int minLength) = await members
            .ProvisionMemberAsync(email, name, password, this.MustChangePassword, this.Roles(), ct).ConfigureAwait(false);
        if (generation != _generation)
        {
            return null;
        }

        if (status == OpStatus.Ok)
        {
            return new PersonAdded(Guid.Empty, memberId, FirstPasswordCounts: false);
        }

        // Without an answer the account may be there; a refusal says it is not.
        if (status is OpStatus.Unavailable or OpStatus.Fault)
        {
            this.MayCreate = false;
        }
        else if (!repeated)
        {
            _accountSent = null;
        }

        this.MinPasswordLength = minLength;
        this.ErrorKey = minLength > 0 ? ScreenErrors.PasswordTooShort
            : status == OpStatus.Forbidden ? "Person_Error_NeedsAdmin"
            : status == OpStatus.Conflict ? repeated ? "Person_Error_MaybeAdded" : "Person_Error_EmailTaken"
            : ScreenErrors.ForStatus(status);
        this.FieldInError = minLength > 0 ? FormField.Password
            : status == OpStatus.Conflict && !repeated ? FormField.Email
            : FormField.None;
        return null;
    }

    private async Task<PersonAdded?> CreateAsync(
        IStaffRecordSocketClient client,
        string name,
        string email,
        int generation,
        CancellationToken ct)
    {
        _recordSent.Add((name, email));
        OpStatus status = await client.CreateAsync(_recordId, name, email, ct).ConfigureAwait(false);
        if (generation != _generation)
        {
            return null;
        }

        if (status == OpStatus.Ok)
        {
            return new PersonAdded(_recordId, Guid.Empty, FirstPasswordCounts: false);
        }

        this.MayCreate = false;
        this.ErrorKey = ScreenErrors.ForStatus(status);
        return null;
    }

    // The first send did make the account: what was typed since is put right on it.
    private async Task<PersonAdded?> CorrectAccountAsync(
        PersonRow made,
        (string Name, string Email) sent,
        string name,
        string email,
        string password,
        int generation,
        CancellationToken ct)
    {
        bool nameChanged = name != sent.Name;
        bool emailChanged = email.Length > 0 && !string.Equals(email, sent.Email, StringComparison.OrdinalIgnoreCase);
        if ((nameChanged || emailChanged) && _can(AdminPermissions.MemberUpdate) && _members() is { } members)
        {
            OpStatus status = await members
                .UpdateMemberByAdminAsync(made.AccountMemberId, nameChanged ? name : string.Empty, emailChanged ? email : string.Empty, ct)
                .ConfigureAwait(false);
            if (generation != _generation)
            {
                return null;
            }

            if (status != OpStatus.Ok)
            {
                this.ErrorKey = status == OpStatus.Conflict ? "Person_Error_EmailTaken" : ScreenErrors.ForStatus(status);
                this.FieldInError = status == OpStatus.Conflict ? FormField.Email : FormField.None;
                return null;
            }
        }

        return new PersonAdded(made.RecordId, made.AccountMemberId, FirstPasswordCounts: password.Length > 0);
    }

    // The first send did make the person: what was typed since is saved, and the sign-in given to that same person.
    private async Task<PersonAdded?> FinishRecordAsync(
        IStaffRecordSocketClient client,
        StaffRecordSnapshot record,
        string name,
        string email,
        string password,
        int generation,
        CancellationToken ct)
    {
        for (int attempt = 0; ; attempt++)
        {
            StaffPersonal stored = record.Personal;
            if (Same(stored, name, email))
            {
                break;
            }

            if (!_recordSent.Exists(s => Same(stored, s.Name, s.Email)) || attempt > 1)
            {
                this.ErrorKey = "Staff_Error_Stale";
                return null;
            }

            OpStatus saved = await client
                .SavePersonalAsync(_recordId, record.Version, stored with { Name = name, Email = email }, ct).ConfigureAwait(false);
            if (generation != _generation)
            {
                return null;
            }

            if (saved is not (OpStatus.Ok or OpStatus.Stale))
            {
                this.ErrorKey = saved == OpStatus.Conflict ? "Staff_Error_Hold" : ScreenErrors.ForStatus(saved);
                return null;
            }

            // Sent now: a lost answer must not make it look like somebody else's change.
            _recordSent.Add((name, email));
            (OpStatus read, StaffRecordSnapshot? present) = await client.GetAsync(_recordId, ct).ConfigureAwait(false);
            if (generation != _generation)
            {
                return null;
            }

            if (read != OpStatus.Ok || present is null)
            {
                this.ErrorKey = ScreenErrors.ForStatus(read);
                return null;
            }

            record = present;
        }

        if (record.AccountMemberId != Guid.Empty)
        {
            return new PersonAdded(_recordId, record.AccountMemberId, FirstPasswordCounts: password.Length > 0);
        }

        if (password.Length == 0)
        {
            return new PersonAdded(_recordId, Guid.Empty, FirstPasswordCounts: false);
        }

        this.ChoseSignIn = true;
        this.Password = string.Empty;
        GiveSignInRequest.Outcome given = await GiveSignInRequest
            .GiveAsync(client, _recordId, record.Version, new SignInGrant(email, name, password, this.MustChangePassword, this.Roles()), ct)
            .ConfigureAwait(false);
        if (generation != _generation)
        {
            return null;
        }

        this.MinPasswordLength = given.MinPasswordLength;
        this.ErrorKey = given.ErrorKey;
        this.FieldInError = given.Field;
        return given.ErrorKey is null ? new PersonAdded(_recordId, given.AccountId, given.FirstPasswordCounts) : null;
    }

    private RoleGrantWire[] Roles()
        => _can(AdminPermissions.RoleRead) ? [.. this.RoleSlugs.Select(RoleGrantWire.Permanent)] : [];

    private static bool Same(StaffPersonal stored, string name, string email)
        => stored.Name == name && string.Equals(stored.Email, email, StringComparison.OrdinalIgnoreCase);
}
