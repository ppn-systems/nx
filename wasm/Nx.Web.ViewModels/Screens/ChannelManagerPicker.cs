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
using Nx.Web.ViewModels.Text;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// State of the dialog that appoints, changes or removes the manager of a channel account. The member list is the
/// active members of the organization (the server caps it); the server decides who may be appointed.
/// </summary>
public sealed class ChannelManagerPicker : IDisposable
{
    private readonly Func<IChannelAccountSocketClient?> _omni;
    private readonly Func<IMemberSocketClient?> _identity;
    private readonly Func<Task> _reload;
    private readonly Dictionary<Guid, OrganizationMemberSnapshot> _memberById = [];
    private IReadOnlyList<OrganizationMemberSnapshot> _members = [];
    private string[] _foldedNames = [];
    private string[] _foldedEmails = [];
    private bool _loaded;

    /// <summary>Initializes the picker; <paramref name="reload"/> refreshes the account list after a successful change.</summary>
    public ChannelManagerPicker(Func<IChannelAccountSocketClient?> omni, Func<IMemberSocketClient?> identity, Func<Task> reload)
    {
        _omni = omni;
        _identity = identity;
        _reload = reload;
        this.Filtered = [];
    }

    /// <summary>Raised after any state change.</summary>
    public event Action? Changed;

    /// <summary>Gets a value indicating whether the dialog is open.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>Gets the account being edited.</summary>
    public ChannelAccountSnapshot? Target { get; private set; }

    /// <summary>Gets the search text.</summary>
    public string Query { get; private set; } = string.Empty;

    /// <summary>Gets a value indicating whether the member list is being loaded.</summary>
    public bool IsLoadingMembers { get; private set; }

    /// <summary>Gets a value indicating whether the member list was loaded successfully, so an absent member really is not active.</summary>
    public bool HasLoadedMembers => _loaded && !this.MembersUnavailable;

    /// <summary>Gets a value indicating whether the member list could not be loaded.</summary>
    public bool MembersUnavailable { get; private set; }

    /// <summary>Gets a value indicating whether a command is in flight.</summary>
    public bool IsBusy { get; private set; }

    /// <summary>Gets the resource key of the last error, or <see langword="null"/>.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Gets the selected member; <see cref="Guid.Empty"/> means none.</summary>
    public Guid SelectedMemberId { get; private set; }

    /// <summary>Gets the members matching <see cref="Query"/>, ordered by name.</summary>
    public IReadOnlyList<OrganizationMemberSnapshot> Filtered { get; private set; }

    /// <summary>Gets a value indicating whether the selection can be saved.</summary>
    public bool CanSave
        => this.IsOpen && !this.IsBusy && !this.MembersUnavailable && this.Target is { } target
            && this.SelectedMemberId != Guid.Empty && this.SelectedMemberId != target.ManagerMemberId;

    /// <summary>Gets a value indicating whether the current manager can be removed.</summary>
    public bool CanClear => this.IsOpen && !this.IsBusy && this.Target is { } target && target.ManagerMemberId != Guid.Empty;

    /// <summary>Gets the display name of an active member, or <see langword="null"/> when the id is not an active member.</summary>
    public string? NameOf(Guid memberId)
        => memberId != Guid.Empty && _memberById.TryGetValue(memberId, out OrganizationMemberSnapshot? member) ? member.DisplayName : null;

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

    /// <summary>Loads the member list once; <paramref name="force"/> reloads it.</summary>
    public async Task EnsureMembersAsync(bool force = false, CancellationToken ct = default)
    {
        if (this.IsLoadingMembers || (_loaded && !force && !this.MembersUnavailable))
        {
            return;
        }

        IMemberSocketClient? identity = _identity();
        if (identity is null)
        {
            this.MembersUnavailable = true;
            this.RaiseChanged();
            return;
        }

        this.IsLoadingMembers = true;
        this.RaiseChanged();
        try
        {
            (OpStatus status, IReadOnlyList<OrganizationMemberSnapshot> members) = await identity.ListOrganizationMembersAsync(ct).ConfigureAwait(false);
            this.MembersUnavailable = status != OpStatus.Ok;
            this.SetMembers(status == OpStatus.Ok ? members : []);
            _loaded = status == OpStatus.Ok;
            _memberById.Clear();
            foreach (OrganizationMemberSnapshot member in _members)
            {
                _memberById[member.MemberId] = member;
            }
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex))
        {
            this.MembersUnavailable = true;
        }
        finally
        {
            this.IsLoadingMembers = false;
            this.Refilter();
            this.RaiseChanged();
        }
    }

    /// <summary>Reloads the member list after it failed.</summary>
    public Task RetryAsync() => this.EnsureMembersAsync(force: true);

    /// <summary>Opens the dialog for <paramref name="account"/> with its current manager selected.</summary>
    public async Task OpenAsync(ChannelAccountSnapshot account)
    {
        ArgumentNullException.ThrowIfNull(account);
        this.Target = account;
        this.IsOpen = true;
        this.IsBusy = false;
        this.Query = string.Empty;
        this.ErrorKey = null;
        this.SelectedMemberId = account.ManagerMemberId;
        this.Refilter();
        this.RaiseChanged();
        await this.EnsureMembersAsync().ConfigureAwait(false);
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
        this.RaiseChanged();
    }

    /// <summary>Sets the search text.</summary>
    public void SetQuery(string? text)
    {
        this.Query = text ?? string.Empty;
        this.Refilter();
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
    public void Dispose() => this.Changed = null;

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

        this.IsBusy = true;
        this.ErrorKey = null;
        this.RaiseChanged();
        OpStatus status;
        try
        {
            status = await omni.SetChannelAccountManagerAsync(target.ChannelAccountId, managerMemberId).ConfigureAwait(false);
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex))
        {
            this.IsBusy = false;
            this.ErrorKey = ScreenErrors.Network;
            this.RaiseChanged();
            return false;
        }

        this.IsBusy = false;
        if (status != OpStatus.Ok)
        {
            this.ErrorKey = ScreenErrors.ForStatus(status);
            this.RaiseChanged();
            return false;
        }

        this.IsOpen = false;
        this.Target = null;
        this.RaiseChanged();
        await _reload().ConfigureAwait(false);
        return true;
    }

    private void SetMembers(IReadOnlyList<OrganizationMemberSnapshot> members)
    {
        _members = members;
        _foldedNames = new string[members.Count];
        _foldedEmails = new string[members.Count];
        for (int i = 0; i < members.Count; i++)
        {
            _foldedNames[i] = VietnameseText.Fold(members[i].DisplayName);
            _foldedEmails[i] = VietnameseText.Fold(members[i].Email);
        }
    }

    private void Refilter()
    {
        string q = VietnameseText.FoldQuery(this.Query);
        List<OrganizationMemberSnapshot> matches = [];
        for (int i = 0; i < _members.Count; i++)
        {
            if (VietnameseText.ContainsPrefolded(_foldedNames[i], q) || VietnameseText.ContainsPrefolded(_foldedEmails[i], q))
            {
                matches.Add(_members[i]);
            }
        }

        this.Filtered = [.. matches.OrderBy(static m => m.DisplayName, StringComparer.CurrentCultureIgnoreCase)];
    }

    private void RaiseChanged() => this.Changed?.Invoke();
}
