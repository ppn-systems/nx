// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Shell.Services.Abstractions;
using Nx.Shell.Services.Session;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

namespace Nx.Shell.Services.Contacts;

/// <summary>
/// The one source of member names of an account on a server: the organization directory, what rooms tell, and what was
/// remembered in the local store. A name once learnt stays, so a member who left keeps it; an erased member loses it.
/// </summary>
internal sealed class MemberDirectoryService
{
    private static readonly IReadOnlyDictionary<Guid, string> s_noNames = FrozenDictionary<Guid, string>.Empty;

    private readonly IMemberSocketClient _socket;
    private readonly IWorkspaceSessionState _state;
    private readonly ILocalWorkspaceStore? _store;
    private readonly Lock _lock = new();
    private readonly HashSet<Guid> _erased = [];

    // Ids a listing did not have: they cause no further request until the directory is refreshed.
    private readonly HashSet<Guid> _unlisted = [];

    // Ids a pushed message asked for: each starts at most one request until the directory is refreshed.
    private readonly HashSet<Guid> _asked = [];

    private IReadOnlyDictionary<Guid, string>? _names;
    private Task<bool>? _fetch;
    private Task? _hydration;

    // A refused or failed listing is not asked again for messages until the directory is refreshed.
    private bool _failed;
    private int _refreshes;
    private Task _saves = Task.CompletedTask;

    public MemberDirectoryService(IMemberSocketClient socket, IWorkspaceSessionState state, ILocalWorkspaceStore? store = null)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(state);
        _socket = socket;
        _state = state;
        _store = store;
    }

    /// <summary>Raised when a name was learnt, changed or erased.</summary>
    internal event Action? Changed;

    /// <summary>Returns the cached names, or an empty map when no directory was loaded yet; never calls the socket.</summary>
    internal IReadOnlyDictionary<Guid, string> CachedNames()
    {
        lock (_lock)
        {
            return _names ?? s_noNames;
        }
    }

    /// <summary>The known name of a member, and whether the member is erased; never calls the socket.</summary>
    internal (string? Name, bool IsErased) Find(Guid memberId)
    {
        lock (_lock)
        {
            return _erased.Contains(memberId)
                ? (null, true)
                : (_names is not null && _names.TryGetValue(memberId, out string? name) ? name : null, false);
        }
    }

    /// <summary>Waits for the remembered names, read from the local store once.</summary>
    internal Task HydrateAsync()
    {
        lock (_lock)
        {
            return _hydration ??= this.HydrateCoreAsync();
        }
    }

    /// <summary>Lists the other members of the organization; a failed or empty listing is an empty list.</summary>
    public async Task<IReadOnlyList<ConversationMemberItem>> LoadOrganizationDirectoryAsync(CancellationToken ct = default)
    {
        (_, IReadOnlyList<ConversationMemberItem> members) = await this.ListAsync(ct).ConfigureAwait(false);
        this.Learn(members);
        return members;
    }

    /// <summary>Returns member id to display name, refreshing the cached directory when an id is unknown.</summary>
    internal async Task<IReadOnlyDictionary<Guid, string>> GetMemberNamesAsync(IReadOnlyList<Guid> neededIds, CancellationToken ct)
    {
        await this.HydrateAsync().WaitAsync(ct).ConfigureAwait(false);

        Task<bool> fetch;
        lock (_lock)
        {
            if (_names is not null && this.AllSettled(neededIds))
            {
                return _names;
            }

            fetch = this.FetchLocked();
        }

        if (await fetch.WaitAsync(ct).ConfigureAwait(false))
        {
            lock (_lock)
            {
                for (int i = 0; i < neededIds.Count; i++)
                {
                    this.NoteUnlistedLocked(neededIds[i]);
                }
            }
        }

        lock (_lock)
        {
            return _names ?? new Dictionary<Guid, string> { [_state.Account.MemberId] = _state.Account.DisplayName };
        }
    }

    /// <summary>A shown message has this sender: an unknown one starts one request in the background.</summary>
    internal void Want(Guid memberId)
    {
        lock (_lock)
        {
            if (!_failed && this.IsUnknownLocked(memberId) && _asked.Add(memberId))
            {
                _ = this.FetchLocked();
            }
        }
    }

    /// <summary>
    /// Wants each sender, and returns the request that may still name one of them; completed when there is none.
    /// </summary>
    internal Task WantAll(IReadOnlyList<Guid> memberIds)
    {
        lock (_lock)
        {
            bool unknown = false;
            for (int i = 0; i < memberIds.Count; i++)
            {
                this.Want(memberIds[i]);
                unknown |= this.IsUnknownLocked(memberIds[i]);
            }

            return unknown && _fetch is { IsCompleted: false } running ? running : Task.CompletedTask;
        }
    }

    /// <summary>Lists the directory again, in the background: names may have changed, and unknown ids get a new chance.</summary>
    internal void Refresh()
    {
        lock (_lock)
        {
            _asked.Clear();
            _unlisted.Clear();
            _failed = false;
            // A request still in flight may belong to the lost connection, so it is not joined.
            _refreshes++;
            _fetch = null;
            _ = this.FetchLocked();
        }
    }

    /// <summary>Takes names the client was told elsewhere, such as by the member list of a room.</summary>
    /// <param name="members">The members.</param>
    /// <param name="onlyMissing">The source is old (a cached list): a known name is kept.</param>
    internal void Learn(IReadOnlyList<ConversationMemberItem> members, bool onlyMissing = false)
    {
        List<MemberNameEntry> found = new(members.Count);
        for (int i = 0; i < members.Count; i++)
        {
            found.Add(new MemberNameEntry(members[i].MemberId, members[i].DisplayName, IsErased: false));
        }

        this.Merge(found, onlyMissing, persist: true);
    }

    /// <summary>The server said this member was erased: the remembered name is dropped here and on disk.</summary>
    internal void Erase(Guid memberId)
        => this.Merge([new MemberNameEntry(memberId, string.Empty, IsErased: true)], onlyMissing: false, persist: true);

    /// <summary>Waits for the names still being written; the store is closed after this.</summary>
    internal Task FlushAsync()
    {
        lock (_lock)
        {
            return _saves;
        }
    }

    private bool IsUnknownLocked(Guid id)
        => id != Guid.Empty
            && id != _state.Account.MemberId
            && !_erased.Contains(id)
            && !_unlisted.Contains(id)
            && !(_names?.ContainsKey(id) ?? false);

    private bool AllSettled(IReadOnlyList<Guid> ids)
    {
        for (int i = 0; i < ids.Count; i++)
        {
            Guid id = ids[i];
            if (id != Guid.Empty && !_names!.ContainsKey(id) && !_erased.Contains(id) && !_unlisted.Contains(id))
            {
                return false;
            }
        }

        return true;
    }

    private void NoteUnlistedLocked(Guid id)
    {
        if (id != Guid.Empty && !(_names?.ContainsKey(id) ?? false))
        {
            _ = _unlisted.Add(id);
        }
    }

    // Every caller shares the request in flight.
    private Task<bool> FetchLocked()
    {
        if (_fetch is null or { IsCompleted: true })
        {
            _fetch = this.FetchAsync(_refreshes);
        }

        return _fetch;
    }

    // Shared by many callers, so no caller's token cancels it.
    private async Task<bool> FetchAsync(int refreshes)
    {
        // Leaves the caller's lock before the socket is touched.
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        try
        {
            (bool listed, IReadOnlyList<ConversationMemberItem> members) = await this.ListAsync(CancellationToken.None).ConfigureAwait(false);
            if (!listed)
            {
                this.NoteFailure(refreshes);
                return false;
            }

            List<MemberNameEntry> found = new(members.Count);
            for (int i = 0; i < members.Count; i++)
            {
                found.Add(new MemberNameEntry(members[i].MemberId, members[i].DisplayName, IsErased: false));
            }

            lock (_lock)
            {
                foreach (Guid asked in _asked)
                {
                    if (!found.Exists(f => f.MemberId == asked))
                    {
                        this.NoteUnlistedLocked(asked);
                    }
                }

                _failed = false;

                // Even a directory with nobody else in it is a loaded one.
                _names ??= new Dictionary<Guid, string> { [_state.Account.MemberId] = _state.Account.DisplayName };
            }

            this.Merge(found, onlyMissing: false, persist: true);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            this.NoteFailure(refreshes);
            return false;
        }
    }

    // A failure from before the last refresh says nothing about the connection now.
    private void NoteFailure(int refreshes)
    {
        lock (_lock)
        {
            _failed |= refreshes == _refreshes;
        }
    }

    private async Task<(bool Listed, IReadOnlyList<ConversationMemberItem> Members)> ListAsync(CancellationToken ct)
    {
        (OpStatus status, IReadOnlyList<OrganizationMemberSnapshot> members) = await _socket
            .ListOrganizationMembersAsync(ct)
            .ConfigureAwait(false);
        if (status != OpStatus.Ok)
        {
            return (false, []);
        }

        List<ConversationMemberItem> result = new(members?.Count ?? 0);
        for (int i = 0; i < (members?.Count ?? 0); i++)
        {
            OrganizationMemberSnapshot member = members![i];
            if (member.MemberId != _state.Account.MemberId)
            {
                result.Add(WorkspaceModelMapper.MapDirectoryMember(member));
            }
        }

        return (true, result);
    }

    private async Task HydrateCoreAsync()
    {
        if (_store is null)
        {
            return;
        }

        // Leaves the caller's lock before the store is touched.
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        try
        {
            IReadOnlyList<MemberNameEntry> remembered = await _store.LoadMemberNamesAsync().ConfigureAwait(false);
            this.Merge(remembered ?? [], onlyMissing: true, persist: false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Without the remembered names the directory is asked, as on a first start.
        }
    }

    private void Merge(IReadOnlyList<MemberNameEntry> found, bool onlyMissing, bool persist)
    {
        List<MemberNameEntry> changed = [];
        lock (_lock)
        {
            Dictionary<Guid, string>? next = null;
            foreach (MemberNameEntry entry in found)
            {
                Guid id = entry.MemberId;
                if (id == Guid.Empty || id == _state.Account.MemberId || _erased.Contains(id))
                {
                    continue;
                }

                string? known = null;
                _ = (next ?? _names)?.TryGetValue(id, out known);
                if (!entry.IsErased && (string.IsNullOrWhiteSpace(entry.DisplayName) || known == entry.DisplayName || (onlyMissing && known is not null)))
                {
                    continue;
                }

                next ??= _names is null
                    ? new Dictionary<Guid, string> { [_state.Account.MemberId] = _state.Account.DisplayName }
                    : new Dictionary<Guid, string>(_names);
                if (entry.IsErased)
                {
                    _ = _erased.Add(id);
                    _ = next.Remove(id);
                }
                else
                {
                    next[id] = entry.DisplayName;
                }

                changed.Add(entry);
            }

            if (changed.Count == 0)
            {
                return;
            }

            _names = next;
            if (persist && _store is not null)
            {
                _saves = this.SaveAsync(_saves, changed);
            }
        }

        this.Changed?.Invoke();
    }

    private async Task SaveAsync(Task previous, List<MemberNameEntry> entries)
    {
        await previous.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        try
        {
            await _store!.SaveMemberNamesAsync(entries).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Best-effort cache write: never surface or log a member name.
        }
    }
}
