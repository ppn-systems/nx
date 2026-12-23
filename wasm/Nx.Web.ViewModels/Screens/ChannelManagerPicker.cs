// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Socket.Omnichannel;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// State of the dialog that appoints, changes or removes the manager of a channel account, and the names of the managers
/// the accounts list shows. People are searched on the server; the server decides who may be appointed.
/// </summary>
public sealed class ChannelManagerPicker : IDisposable
{
    private readonly Func<IChannelAccountSocketClient?> _omni;
    private readonly Func<IMemberSocketClient?> _identity;
    private readonly Func<Task> _reload;
    private readonly Dictionary<Guid, OrganizationMemberSnapshot> _memberById = [];
    private readonly HashSet<Guid> _wanted = [];
    private readonly HashSet<Guid> _lookedUp = [];
    private readonly HashSet<Guid> _gone = [];
    private int _lookupsLeft = MemberReading.LookupBudget;
    private bool _loaded;
    private bool _complete;
    private Task? _loading;
    private Task? _naming;
    private ScreenCommand _command = new();

    /// <summary>Initializes the picker; <paramref name="reload"/> refreshes the account list after a successful change.</summary>
    public ChannelManagerPicker(
        Func<IChannelAccountSocketClient?> omni,
        Func<IMemberSocketClient?> identity,
        Func<Task> reload,
        TimeProvider? time = null)
    {
        _omni = omni;
        _identity = identity;
        _reload = reload;
        this.Search = new MemberSearch(identity, time);
        this.Search.Changed += this.OnSearchChanged;
    }

    /// <summary>Raised after any state change.</summary>
    public event Action? Changed;

    /// <summary>Gets a value indicating whether the dialog is open.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>Gets the account being edited.</summary>
    public ChannelAccountSnapshot? Target { get; private set; }

    /// <summary>Gets the search of the dialog.</summary>
    public MemberSearch Search { get; }

    /// <summary>Gets a value indicating whether a first page of names arrived.</summary>
    public bool HasLoadedMembers => _loaded;

    /// <summary>Gets a value indicating whether a command is in flight.</summary>
    public bool IsBusy => _command.IsBusy;

    /// <summary>Gets the resource key of the last error, or <see langword="null"/>.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Gets the selected member; <see cref="Guid.Empty"/> means none.</summary>
    public Guid SelectedMemberId { get; private set; }

    /// <summary>Gets the chosen member when no row of the search shows them, so that the choice stays visible.</summary>
    public OrganizationMemberSnapshot? Chosen
    {
        get
        {
            Guid id = this.SelectedMemberId;
            if (id == Guid.Empty || !_memberById.TryGetValue(id, out OrganizationMemberSnapshot? member))
            {
                return null;
            }

            IReadOnlyList<OrganizationMemberSnapshot> rows = this.Search.Results;
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].MemberId == id)
                {
                    return null;
                }
            }

            return member;
        }
    }

    /// <summary>Gets a value indicating whether the selection can be saved.</summary>
    public bool CanSave
        => this.IsOpen && !this.IsBusy && this.Target is { } target
            && this.SelectedMemberId != Guid.Empty && this.SelectedMemberId != target.ManagerMemberId;

    /// <summary>Gets a value indicating whether the current manager can be removed.</summary>
    public bool CanClear => this.IsOpen && !this.IsBusy && this.Target is { } target && target.ManagerMemberId != Guid.Empty;

    /// <summary>Gets the display name of a member read so far, or <see langword="null"/>.</summary>
    public string? NameOf(Guid memberId)
        => memberId != Guid.Empty && _memberById.TryGetValue(memberId, out OrganizationMemberSnapshot? member) ? member.DisplayName : null;

    /// <summary>Returns whether what was read proves that this id is no longer a member to name.</summary>
    public bool IsGone(Guid memberId)
        => memberId != Guid.Empty && _loaded && !_memberById.ContainsKey(memberId) && (_complete || _gone.Contains(memberId));

    /// <summary>Gets the first letter of the first and of the last word of <paramref name="name"/>, upper-case; <c>?</c> when blank.</summary>
    public static string Initials(string? name)
    {
        string[] words = (name ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return "?";
        }

        string first = words[0][..1].ToUpperInvariant();
        return words.Length == 1 ? first : first + words[^1][..1].ToUpperInvariant();
    }

    /// <summary>Reads the first page of names once, in one request; a failed read is tried again by the next call.</summary>
    public Task EnsureMembersAsync(CancellationToken ct = default)
    {
        if (_loaded)
        {
            return Task.CompletedTask;
        }

        return _loading is { IsCompleted: false } running ? running : _loading = this.LoadNamesAsync(ct);
    }

    /// <summary>
    /// Names the managers the first page did not reach, one request each and at most
    /// <see cref="MemberReading.LookupBudget"/> of them; an id asked once is not asked again.
    /// </summary>
    public Task NameManagersAsync(IEnumerable<Guid> managerIds)
    {
        ArgumentNullException.ThrowIfNull(managerIds);
        foreach (Guid id in managerIds)
        {
            if (id != Guid.Empty && !_memberById.ContainsKey(id) && !_lookedUp.Contains(id))
            {
                _ = _wanted.Add(id);
            }
        }

        if (_wanted.Count == 0)
        {
            return this.EnsureMembersAsync();
        }

        return _naming is { IsCompleted: false } running ? running : _naming = this.LookUpAsync();
    }

    /// <summary>Opens the dialog for <paramref name="account"/> with its current manager selected.</summary>
    public async Task OpenAsync(ChannelAccountSnapshot account)
    {
        ArgumentNullException.ThrowIfNull(account);
        this.Target = account;
        this.IsOpen = true;
        // A new dialog is not blocked by a command of a closed one.
        _command = new ScreenCommand();
        this.ErrorKey = null;
        this.SelectedMemberId = account.ManagerMemberId;
        this.RaiseChanged();
        await this.Search.OpenAsync().ConfigureAwait(false);
        if (this.IsOpen)
        {
            await this.ReadManagerAsync(account.ManagerMemberId).ConfigureAwait(false);
        }
    }

    /// <summary>Closes the dialog.</summary>
    public void Close()
    {
        if (!this.IsOpen)
        {
            return;
        }

        this.IsOpen = false;
        this.Target = null;
        this.ErrorKey = null;
        this.Search.Close();
        this.RaiseChanged();
    }

    /// <summary>Selects a member.</summary>
    public void Select(Guid memberId)
    {
        this.SelectedMemberId = memberId;
        this.ErrorKey = null;
        this.RaiseChanged();
    }

    /// <summary>Appoints the selected member.</summary>
    public Task<bool> SaveAsync() => this.CanSave ? this.SendAsync(this.SelectedMemberId) : Task.FromResult(false);

    /// <summary>Removes the current manager.</summary>
    public Task<bool> ClearAsync() => this.CanClear ? this.SendAsync(Guid.Empty) : Task.FromResult(false);

    /// <inheritdoc />
    public void Dispose()
    {
        this.Changed = null;
        this.Search.Dispose();
    }

    private async Task<bool> SendAsync(Guid managerMemberId)
    {
        IChannelAccountSocketClient? omni = _omni();
        if (this.Target is not { } target || this.IsBusy)
        {
            return false;
        }

        if (omni is null)
        {
            this.ErrorKey = ScreenErrors.Network;
            this.RaiseChanged();
            return false;
        }

        bool saved = await _command.RunAsync(
            () => omni.SetChannelAccountManagerAsync(target.ChannelAccountId, managerMemberId),
            k => this.ErrorKey = k,
            CancellationToken.None,
            started: this.RaiseChanged).ConfigureAwait(false);
        if (!saved)
        {
            this.RaiseChanged();
            return false;
        }

        this.IsOpen = false;
        this.Target = null;
        this.Search.Close();
        this.RaiseChanged();
        await _reload().ConfigureAwait(false);
        return true;
    }

    private async Task LoadNamesAsync(CancellationToken ct)
    {
        IMemberSocketClient? identity = _identity();
        if (identity is null)
        {
            return;
        }

        try
        {
            MemberSearchSnapshot page = await identity
                .SearchOrganizationMembersAsync(string.Empty, MemberSearchSnapshot.MaxPageSize, string.Empty, Guid.Empty, ct)
                .ConfigureAwait(false);
            if (page.Status == OpStatus.Ok)
            {
                this.Remember(page.Members);
                _complete = !page.HasMore;
                _loaded = true;
                this.RaiseChanged();
            }
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            // Without names the accounts say only that a manager is set; the next call asks again.
        }
    }

    // The manager of the open dialog is shown as chosen, so they are asked for whatever the list has spent of its budget.
    // Only a viewer whom the list answered asks: a refused one sees no name here either.
    private async Task ReadManagerAsync(Guid managerId)
    {
        await this.EnsureMembersAsync().ConfigureAwait(false);
        if (managerId != Guid.Empty && !_memberById.ContainsKey(managerId) && !_gone.Contains(managerId)
            && _loaded && !_complete && _identity() is { } identity)
        {
            _ = await this.LookUpOneAsync(identity, managerId).ConfigureAwait(false);
        }
    }

    // Returns false when the server gave no answer about this id (failed, refused or rate limited).
    private async Task<bool> LookUpOneAsync(IMemberSocketClient identity, Guid id)
    {
        try
        {
            (OpStatus status, MemberProfileSnapshot? profile) = await identity.GetMemberProfileAsync(id).ConfigureAwait(false);
            if (status == OpStatus.Ok && profile is not null && !string.IsNullOrWhiteSpace(profile.DisplayName))
            {
                _memberById[id] = new OrganizationMemberSnapshot(id, profile.DisplayName, profile.Email);
            }
            else if (status == OpStatus.NotFound)
            {
                _ = _gone.Add(id);
            }
            else
            {
                return false;
            }

            _ = _lookedUp.Add(id);
            this.RaiseChanged();
            return true;
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, CancellationToken.None))
        {
            return false;
        }
    }

    private async Task LookUpAsync()
    {
        await this.EnsureMembersAsync().ConfigureAwait(false);
        IMemberSocketClient? identity = _identity();
        if (!_loaded || identity is null)
        {
            return;
        }

        // A complete list already said who is not there.
        while (!_complete && _lookupsLeft > 0 && _wanted.Count > 0)
        {
            Guid id = _wanted.First();
            _ = _wanted.Remove(id);
            if (_memberById.ContainsKey(id))
            {
                continue;
            }

            if (!await this.LookUpOneAsync(identity, id).ConfigureAwait(false))
            {
                return;
            }

            _lookupsLeft--;
        }

        _wanted.Clear();
    }

    private void Remember(IReadOnlyList<OrganizationMemberSnapshot> members)
    {
        for (int i = 0; i < members.Count; i++)
        {
            _memberById[members[i].MemberId] = members[i];
        }
    }

    private void OnSearchChanged()
    {
        this.Remember(this.Search.Results);
        this.RaiseChanged();
    }

    private void RaiseChanged() => this.Changed?.Invoke();
}
