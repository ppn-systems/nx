// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens;

/// <summary>A record that was created, or found again after a repeat.</summary>
/// <param name="RecordId">The record.</param>
/// <param name="AccountId">The account it was to be linked to, or empty.</param>
/// <param name="LinkErrorKey">Why the link was not made, or null.</param>
public sealed record StaffCreated(Guid RecordId, Guid AccountId, string? LinkErrorKey);

/// <summary>
/// The form that creates a record from a name, and links it when it was opened for an account. Its id is made once, so
/// that a repeat makes no second record. Before it creates, it shows who of that name is already there.
/// </summary>
public sealed class StaffCreateFlow
{
    private readonly Func<IStaffRecordSocketClient?> _client;
    private readonly Func<string, bool> _can;
    private Guid _recordId;
    private string? _sentName;
    private int _generation;
    private string _name = string.Empty;

    /// <summary>Initializes a closed form.</summary>
    public StaffCreateFlow(Func<IStaffRecordSocketClient?> client, Func<string, bool> can)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(can);
        _client = client;
        _can = can;
    }

    /// <summary>Gets a value indicating whether the form is open.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>Gets the account the record is created for, or empty.</summary>
    public Guid AccountId { get; private set; }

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

    /// <summary>Gets the records of this name that are there already, those of who left included.</summary>
    public IReadOnlyList<StaffRecordRow> Matches { get; private set; } = [];

    /// <summary>Gets a value indicating whether there are more such records than shown.</summary>
    public bool HasMoreMatches { get; private set; }

    /// <summary>Gets a value indicating whether the matches were shown and the next submit creates.</summary>
    public bool MayCreate { get; private set; }

    /// <summary>Gets a value indicating whether a request is in flight.</summary>
    public bool IsBusy { get; private set; }

    /// <summary>Gets the localization key of why the last submit failed, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Opens the form, for an account with that account's name.</summary>
    public void Open(string name = "", Guid accountId = default)
    {
        if (!_can(AdminPermissions.StaffRecordRead) || !_can(AdminPermissions.StaffRecordManage))
        {
            return;
        }

        this.Close();
        _recordId = Guid.CreateVersion7();
        _name = name;
        this.AccountId = accountId;
        this.IsOpen = true;
    }

    /// <summary>Closes the form and drops what it holds.</summary>
    public void Close()
    {
        _generation++;
        this.IsOpen = false;
        this.IsBusy = false;
        this.AccountId = Guid.Empty;
        this.Matches = [];
        this.HasMoreMatches = false;
        this.MayCreate = false;
        this.ErrorKey = null;
        _name = string.Empty;
        _recordId = Guid.Empty;
        _sentName = null;
    }

    /// <summary>
    /// Searches for the name first and creates when nobody has it; otherwise the second submit creates.
    /// </summary>
    /// <returns>The record once it is there; null while the form stays open.</returns>
    public async Task<StaffCreated?> SubmitAsync(CancellationToken ct = default)
    {
        IStaffRecordSocketClient? client = _client();
        string name = this.Name.Trim();
        if (!this.IsOpen || this.IsBusy || client is null || name.Length == 0)
        {
            return null;
        }

        int generation = _generation;
        Guid recordId = _recordId;
        Guid accountId = this.AccountId;
        this.IsBusy = true;
        this.ErrorKey = null;
        try
        {
            if (!this.MayCreate)
            {
                (OpStatus searched, StaffRecordPage? page) = await client
                    .ListAsync(new StaffRecordQuery(name, StaffEmploymentFilter.All), ct).ConfigureAwait(false);
                if (generation != _generation || name != this.Name.Trim())
                {
                    return null;
                }

                if (searched != OpStatus.Ok || page is null)
                {
                    this.ErrorKey = ScreenErrors.ForStatus(searched);
                    return null;
                }

                // A record of this very form, made by a submit whose answer was lost, is not somebody else.
                this.Matches = [.. page.Records.Where(r => r.RecordId != recordId)];
                this.HasMoreMatches = page.HasMore;
                this.MayCreate = true;
                if (this.Matches.Count > 0)
                {
                    return null;
                }
            }

            string? sentBefore = _sentName;
            _sentName = name;
            OpStatus status = await client.CreateAsync(recordId, name, ct).ConfigureAwait(false);
            if (generation != _generation)
            {
                return null;
            }

            // An earlier send whose answer was lost may have stored the record under the name typed then, and the repeat
            // answers Ok without changing it.
            if (status == OpStatus.Ok && sentBefore is not null && sentBefore != name)
            {
                status = await RenameAsync(client, recordId, name, ct).ConfigureAwait(false);
                if (generation != _generation)
                {
                    return null;
                }
            }

            if (status != OpStatus.Ok)
            {
                this.ErrorKey = ScreenErrors.ForStatus(status);
                return null;
            }

            string? linkError = accountId == Guid.Empty
                ? null
                : await StaffLinking.LinkAsync(client, recordId, accountId, ct).ConfigureAwait(false);
            if (generation != _generation)
            {
                return null;
            }

            this.Close();
            return new StaffCreated(recordId, accountId, linkError);
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            if (generation == _generation)
            {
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

    private static async Task<OpStatus> RenameAsync(IStaffRecordSocketClient client, Guid recordId, string name, CancellationToken ct)
    {
        (OpStatus read, StaffRecordSnapshot? stored) = await client.GetAsync(recordId, ct).ConfigureAwait(false);
        if (read != OpStatus.Ok || stored is null)
        {
            return read == OpStatus.Ok ? OpStatus.Fault : read;
        }

        return stored.Personal.Name == name
            ? OpStatus.Ok
            : await client.SavePersonalAsync(recordId, stored.Version, stored.Personal with { Name = name }, ct).ConfigureAwait(false);
    }
}
