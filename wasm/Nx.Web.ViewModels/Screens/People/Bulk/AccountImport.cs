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
using Nx.Web.ViewModels.Screens.Access;
using Nx.Web.ViewModels.Screens.People.Dialogs;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens.People.Bulk;

/// <summary>Where the accounts-from-a-file dialog is.</summary>
public enum ImportPhase
{
    /// <summary>Closed.</summary>
    Closed,

    /// <summary>Waiting for a file.</summary>
    Choose,

    /// <summary>The lines and their problems; nothing is created yet.</summary>
    Preview,

    /// <summary>Accounts are being created.</summary>
    Running,

    /// <summary>The result and the passwords, shown once.</summary>
    Result,
}

/// <summary>Creates accounts from a CSV file. The file and the passwords live in memory only, until the dialog closes.</summary>
public sealed class AccountImport
{
    private readonly MembersScreen _screen;
    private readonly Func<IMemberSocketClient?> _members;
    private readonly Func<string, bool> _can;
    private readonly Dictionary<BulkItem, (IReadOnlyList<string> Roles, string Password)> _secrets = [];
    private CancellationTokenSource? _abort;

    // Counts the choices of a file; a reading that finishes after a newer one, or after closing, is ignored.
    private int _choice;

    internal AccountImport(MembersScreen screen, Func<IMemberSocketClient?> members, Func<string, bool> can, BulkRunner runner)
    {
        _screen = screen;
        _members = members;
        _can = can;
        this.Runner = runner;
    }

    /// <summary>Gets or sets the name the page shows a role under, which a file may use for it.</summary>
    public Func<OrganizationRoleDefinitionWire, string>? RoleName { get; set; }

    /// <summary>Gets the roles a file is checked against.</summary>
    public IReadOnlyList<OrganizationRoleDefinitionWire> Roles => _screen.Roles;

    /// <summary>Gets the runner of the creation.</summary>
    public BulkRunner Runner { get; }

    /// <summary>Gets where the dialog is.</summary>
    public ImportPhase Phase { get; private set; }

    /// <summary>Gets a value indicating whether the dialog is open.</summary>
    public bool IsOpen => this.Phase != ImportPhase.Closed;

    /// <summary>Gets the lines of the chosen file.</summary>
    public IReadOnlyList<AccountImportLine> Lines { get; private set; } = [];

    /// <summary>Gets the number of lines that will be created.</summary>
    public int ValidCount => this.Lines.Count(static l => l.IsValid);

    /// <summary>Gets the accounts of the creation.</summary>
    public IReadOnlyList<BulkItem> Items { get; private set; } = [];

    /// <summary>Gets the localization key of what is wrong with the file, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether the result was copied or saved.</summary>
    public bool IsSaved { get; private set; }

    /// <summary>Gets a value indicating whether closing was asked for while passwords were not saved.</summary>
    public bool IsConfirmingDiscard { get; private set; }

    /// <summary>Gets a value indicating whether leaving now would lose passwords.</summary>
    public bool HasUnsaved => _secrets.Count > 0 && !this.IsSaved;

    /// <summary>Returns the password of <paramref name="item"/>, or null when no account may exist for it.</summary>
    public string? PasswordOf(BulkItem item)
        => item is { State: BulkState.Done or BulkState.Unsure } && _secrets.TryGetValue(item, out (IReadOnlyList<string> Roles, string Password) secret)
            ? secret.Password
            : null;

    /// <summary>Opens the dialog.</summary>
    public void Open()
    {
        if (this.Phase == ImportPhase.Closed)
        {
            this.Phase = ImportPhase.Choose;
        }
    }

    /// <summary>Records why a chosen file could not be read at all.</summary>
    public void Reject(string errorKey)
    {
        if (this.Phase is not (ImportPhase.Choose or ImportPhase.Preview))
        {
            return;
        }

        _choice++;
        this.Lines = [];
        this.ErrorKey = errorKey;
        this.Phase = ImportPhase.Choose;
    }

    /// <summary>Previews a chosen file against the current member and role lists. Creates nothing.</summary>
    public Task LoadFileAsync(byte[] bytes, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        return this.LoadFileAsync(_ => Task.FromResult(bytes), ct);
    }

    /// <summary>
    /// Reads and previews a chosen file. Choosing another file or closing the dialog meanwhile drops this one,
    /// its failure included.
    /// </summary>
    public async Task LoadFileAsync(Func<CancellationToken, Task<byte[]>> read, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(read);
        if (this.Phase is not (ImportPhase.Choose or ImportPhase.Preview))
        {
            return;
        }

        int choice = ++_choice;
        this.Lines = [];
        this.ErrorKey = null;
        this.Phase = ImportPhase.Choose;
        Task<byte[]> reading = read(ct);
        await ((Task)reading).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (choice != _choice)
        {
            return;
        }

        byte[] bytes = await reading.ConfigureAwait(false);
        if (bytes.Length > AccountFileReader.MaxBytes)
        {
            this.Reject("Import_File_TooBig");
            return;
        }

        if (!AccountFileReader.TryDecode(bytes, out string text))
        {
            this.Reject("Import_File_Encoding");
            return;
        }

        await _screen.LoadAsync(ct).ConfigureAwait(false);
        if (choice != _choice)
        {
            return;
        }

        (string? unread, IReadOnlyList<string> emails) = _screen.ListErrorKey is { } failed
            ? (failed, [])
            : await _screen.ReadEmailsAsync(ct).ConfigureAwait(false);
        if (choice != _choice)
        {
            return;
        }

        if (unread is not null)
        {
            this.Reject(unread);
            return;
        }

        RoleAuthority authority = _screen.Authority();
        string? error = AccountFileReader.Read(
            text,
            emails,
            _screen.Roles,
            slug => authority.CanGive([slug]),
            out IReadOnlyList<AccountImportLine> lines,
            this.RoleName);
        if (error is not null)
        {
            this.Reject(error);
            return;
        }

        this.Lines = lines;
        this.ErrorKey = null;
        this.Phase = ImportPhase.Preview;
    }

    /// <summary>Creates every valid line, each with its own password that must be changed at the first sign-in.</summary>
    public async Task ConfirmAsync(CancellationToken ct = default)
    {
        if (this.Phase != ImportPhase.Preview || this.ValidCount == 0)
        {
            return;
        }

        using CancellationTokenSource abort = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _abort = abort;
        List<BulkItem> items = [];
        foreach (AccountImportLine line in this.Lines.Where(static l => l.IsValid))
        {
            BulkItem item = new() { Name = line.Name, Email = line.Email };
            _secrets[item] = (line.RoleSlugs, InitialPassword.Create());
            items.Add(item);
        }

        this.Items = items;
        this.Phase = ImportPhase.Running;
        await this.Runner.RunAsync(
            items,
            _members,
            async (client, item, token) =>
            {
                (IReadOnlyList<string> roles, string password) = _secrets[item];
                RoleGrantWire[] grants = [.. roles.Select(RoleGrantWire.Permanent)];
                (OpStatus status, _, int minPasswordLength) = await client
                    .ProvisionMemberAsync(item.Email, item.Name, password, true, grants, token)
                    .ConfigureAwait(false);
                if (status != OpStatus.Invalid || minPasswordLength <= password.Length)
                {
                    return status;
                }

                // The organization asks for longer passwords than are generated by default: make one that long.
                password = InitialPassword.Create(minPasswordLength);
                _secrets[item] = (roles, password);
                return (await client.ProvisionMemberAsync(item.Email, item.Name, password, true, grants, token).ConfigureAwait(false)).Status;
            },
            () => _can(AdminPermissions.MemberCreate),
            RefusalKey,
            ct: abort.Token).ConfigureAwait(false);
        _abort = null;
        if (abort.IsCancellationRequested)
        {
            this.Discard();
            return;
        }

        // A password without a possible account is of no use to anyone.
        foreach (BulkItem item in items.Where(static i => i.State is BulkState.Refused or BulkState.NotTried))
        {
            _ = _secrets.Remove(item);
        }

        this.Phase = ImportPhase.Result;
        await _screen.LoadAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// The result as rows: a header, then every account with its password, when it has one, and how it ended.
    /// Write it with <see cref="Text.CsvText.Write"/>.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<string>> ResultRows(IReadOnlyList<string> header, Func<BulkItem, string> outcome)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(outcome);
        return [header, .. this.Items.Select(i => (IReadOnlyList<string>)[i.Name, i.Email, this.PasswordOf(i) ?? string.Empty, outcome(i)])];
    }

    /// <summary>Records that the administrator copied or saved the result.</summary>
    public void MarkSaved() => this.IsSaved = true;

    /// <summary>Closes the dialog. With unsaved passwords it first asks; the next call drops them.</summary>
    public void Close()
    {
        if (this.Phase == ImportPhase.Running)
        {
            return;
        }

        if (this.Phase == ImportPhase.Result && this.HasUnsaved && !this.IsConfirmingDiscard)
        {
            this.IsConfirmingDiscard = true;
            return;
        }

        this.Discard();
    }

    /// <summary>Returns from the question of <see cref="Close"/> to the result.</summary>
    public void KeepResult() => this.IsConfirmingDiscard = false;

    /// <summary>Ends a creation and drops the passwords because the page is left.</summary>
    public void Abort()
    {
        _abort?.Cancel();
        if (this.Phase != ImportPhase.Running)
        {
            this.Discard();
        }
    }

    private static string RefusalKey(OpStatus status)
        => status == OpStatus.Forbidden ? "Import_Reason_Forbidden"
            : status == OpStatus.Conflict ? "Import_Problem_Exists"
            : ScreenErrors.ForStatus(status);

    private void Discard()
    {
        _choice++;
        _secrets.Clear();
        this.Lines = [];
        this.Items = [];
        this.ErrorKey = null;
        this.IsSaved = false;
        this.IsConfirmingDiscard = false;
        this.Phase = ImportPhase.Closed;
    }
}
