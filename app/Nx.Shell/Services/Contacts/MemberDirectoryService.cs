// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Shell.Services.Abstractions;
using Nx.Shell.Services.Session;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Members;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Contacts.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Storage.Abstractions;

namespace Nx.Shell.Services.Contacts;

/// <summary>
/// The one source of member names of an account on a server: the organization directory, what rooms tell, and what was
/// remembered in the local store. A name once learnt stays, so a member who left keeps it; an erased member loses it.
/// </summary>
internal sealed class MemberDirectoryService : IMemberDirectoryWorkspaceSession
{
    private static readonly IReadOnlyDictionary<Guid, string> s_noNames = FrozenDictionary<Guid, string>.Empty;

    private readonly IMemberSocketClient _socket;
    private readonly IWorkspaceSessionState _state;
    private readonly LocalizationService _loc;
    private readonly ILocalWorkspaceStore? _store;
    private readonly Random _random;
    private readonly Lock _lock = new();
    private readonly HashSet<Guid> _erased = [];

    // Profiles asked per refresh. The server allows 30 per 10 seconds and the profile dialog shares that limit.
    private const int LookupsPerRefresh = 10;

    // How many of those may re-check a member who already has a name; the rest wait for members without one, who may
    // be asked for only after browsing has brought many names in.
    private const int NamedLookupsPerRefresh = 7;

    // Every sender a message asked for, kept across refreshes; with the known names, what the lookups go through.
    private readonly HashSet<Guid> _wanted = [];

    // When each profile was last asked: the one that waited longest goes first. Kept in memory only, so equal waits are
    // drawn at random, or every start would ask the same members and the others never.
    private readonly Dictionary<Guid, (int Refresh, long Order)> _lookedUp = [];

    // Ids a listing did not have: they cause no further request until the directory is refreshed.
    private readonly HashSet<Guid> _unlisted = [];

    // Ids a pushed message asked for: each starts at most one request until the directory is refreshed.
    private readonly HashSet<Guid> _asked = [];

    private IReadOnlyDictionary<Guid, string>? _names;
    private Task<bool>? _fetch;
    private Task? _hydration;

    // A refused or failed listing is not asked again for messages until the directory is refreshed.
    private bool _failed;
    private int _refresh;
    private int _connection;
    private int _fetchConnection;
    private int _lookupsLeft = LookupsPerRefresh;
    private int _namedLookupsLeft = NamedLookupsPerRefresh;
    private long _lookupOrder;
    private HashSet<Guid>? _listed;
    private Task _lookups = Task.CompletedTask;
    private Task _saves = Task.CompletedTask;

    public MemberDirectoryService(IMemberSocketClient socket, IWorkspaceSessionState state, LocalizationService localization, ILocalWorkspaceStore? store = null, Random? random = null)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(localization);
        _loc = localization;
        _socket = socket;
        _state = state;
        _store = store;
        _random = random ?? Random.Shared;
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

    // Members one search page shows; the view asks for the next page at the end of the list.
    internal const int SearchPageSize = 30;

    /// <summary>Asks the server for one page of matching colleagues and remembers their names.</summary>
    public async Task<MemberSearchPage> SearchOrganizationMembersAsync(string query, MemberSearchCursor? after = null, CancellationToken ct = default)
    {
        MemberSearchSnapshot page = await _socket
            .SearchOrganizationMembersAsync(query, SearchPageSize, after?.SortName ?? string.Empty, after?.MemberId ?? Guid.Empty, ct)
            .ConfigureAwait(false);
        if (page.Status != OpStatus.Ok)
        {
            return new MemberSearchPage(page.Status, [], null);
        }

        IReadOnlyList<ConversationMemberItem> members = this.MapOthers(page.Members);
        this.Learn(members);
        return new MemberSearchPage(
            OpStatus.Ok,
            members,
            page.HasMore ? new MemberSearchCursor(page.NextSortName, page.NextMemberId) : null);
    }

    /// <summary>
    /// Names each id, listing the directory and then looking single members up for the ones it does not have. The result
    /// holds every id that could be named and every id that is erased (with an empty name). When every id is one of the
    /// two already, no lookup is waited for.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, string>> ResolveMemberNamesAsync(IReadOnlyList<Guid> memberIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(memberIds);
        IReadOnlyDictionary<Guid, string> names = await this.ResolveNamesAsync(memberIds, ct).ConfigureAwait(false);

        // An erased member comes back with an empty name and is shown by the placeholder everywhere.
        return names.ToDictionary(
            static pair => pair.Key,
            pair => pair.Value.Length == 0 ? _loc.ErasedMemberName : pair.Value);
    }

    internal async Task<IReadOnlyDictionary<Guid, string>> ResolveNamesAsync(IReadOnlyList<Guid> memberIds, CancellationToken ct)
    {
        await this.HydrateAsync().WaitAsync(ct).ConfigureAwait(false);
        lock (_lock)
        {
            for (int i = 0; i < memberIds.Count; i++)
            {
                Guid id = memberIds[i];
                if (id != Guid.Empty && id != _state.Account.MemberId && !_erased.Contains(id) && !(_names?.ContainsKey(id) ?? false))
                {
                    _ = _wanted.Add(id);
                }
            }
        }

        _ = await this.GetMemberNamesAsync(memberIds, ct).ConfigureAwait(false);
        Task lookups;
        lock (_lock)
        {
            if (_listed is not null && _lookups.IsCompleted)
            {
                _lookups = this.LookUpAsync(_connection);
            }

            lookups = memberIds.Any(this.IsNamelessLocked) ? _lookups : Task.CompletedTask;
        }

        await lookups.WaitAsync(ct).ConfigureAwait(false);

        Dictionary<Guid, string> result = [];
        lock (_lock)
        {
            for (int i = 0; i < memberIds.Count; i++)
            {
                Guid id = memberIds[i];
                if (_erased.Contains(id))
                {
                    result[id] = string.Empty;
                }
                else if (id == _state.Account.MemberId)
                {
                    result[id] = _state.Account.DisplayName;
                }
                else if (_names is not null && _names.TryGetValue(id, out string? name))
                {
                    result[id] = name;
                }
            }
        }

        return result;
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
    internal void RequestName(Guid memberId)
    {
        lock (_lock)
        {
            if (!this.IsUnknownLocked(memberId))
            {
                return;
            }

            _ = _wanted.Add(memberId);
            if (!_failed && _asked.Add(memberId))
            {
                _ = this.FetchLocked();
            }
        }
    }

    /// <summary>
    /// Requests each sender, and returns the requests that may still name one of them; completed when there are none.
    /// </summary>
    internal Task RequestNamesAsync(IReadOnlyList<Guid> memberIds)
    {
        lock (_lock)
        {
            bool unknown = false;
            for (int i = 0; i < memberIds.Count; i++)
            {
                this.RequestName(memberIds[i]);
                unknown |= this.IsUnknownLocked(memberIds[i]);
            }

            if (!unknown)
            {
                return Task.CompletedTask;
            }

            return _fetch is { IsCompleted: false } running ? this.SettleAsync(running) : _lookups;
        }
    }

    /// <summary>
    /// Lists the directory again, in the background: names may have changed, and unknown ids get a new chance. A request
    /// already running on this connection is joined.
    /// </summary>
    internal void Refresh()
    {
        lock (_lock)
        {
            _asked.Clear();
            _unlisted.Clear();
            _failed = false;
            _refresh++;
            _lookupsLeft = LookupsPerRefresh;
            _namedLookupsLeft = NamedLookupsPerRefresh;
            _ = this.FetchLocked();
        }
    }

    /// <summary>The connection dropped: answers still to come from it are not used, and are not joined.</summary>
    internal void ConnectionLost()
    {
        lock (_lock)
        {
            _connection++;
        }
    }

    /// <summary>Completes when the requests now running are answered.</summary>
    internal Task IdleAsync()
    {
        lock (_lock)
        {
            return _fetch is { } running ? this.SettleAsync(running) : _lookups;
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

    /// <summary>Takes the name of an answered profile.</summary>
    /// <param name="memberId">The member.</param>
    /// <param name="displayName">
    /// The name in the answer. A blank one is an erasure: every other write of a member's name rejects a blank one.
    /// </param>
    internal void LearnProfile(Guid memberId, string displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName))
        {
            this.Erase(memberId);
        }
        else
        {
            this.Merge([new MemberNameEntry(memberId, displayName, IsErased: false)], onlyMissing: false, persist: true);
        }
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

    private bool IsNamelessLocked(Guid id)
        => id != Guid.Empty
            && id != _state.Account.MemberId
            && !_erased.Contains(id)
            && !(_names?.ContainsKey(id) ?? false);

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
        if (_fetch is null or { IsCompleted: true } || _fetchConnection != _connection)
        {
            _fetchConnection = _connection;
            _fetch = this.FetchAsync(_connection);
        }

        return _fetch;
    }

    // Shared by many callers, so no caller's token cancels it.
    private async Task<bool> FetchAsync(int connection)
    {
        // Leaves the caller's lock before the socket is touched.
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        try
        {
            (bool listed, IReadOnlyList<ConversationMemberItem> members) = await this.ListAsync(CancellationToken.None).ConfigureAwait(false);

            // A remembered erasure has to be known before anything is merged or written.
            await this.HydrateAsync().ConfigureAwait(false);
            lock (_lock)
            {
                if (connection != _connection)
                {
                    return false;
                }
            }

            if (!listed)
            {
                this.NoteFailure(connection);
                return false;
            }

            List<MemberNameEntry> found = new(members.Count);
            for (int i = 0; i < members.Count; i++)
            {
                found.Add(new MemberNameEntry(members[i].MemberId, members[i].DisplayName, IsErased: false));
            }

            lock (_lock)
            {
                _failed = false;

                // Even a directory with nobody else in it is a loaded one.
                _names ??= new Dictionary<Guid, string> { [_state.Account.MemberId] = _state.Account.DisplayName };
            }

            this.Merge(found, onlyMissing: false, persist: true);
            lock (_lock)
            {
                _listed = [.. found.Select(static f => f.MemberId)];
                if (_lookups.IsCompleted)
                {
                    _lookups = this.LookUpAsync(connection);
                }
            }

            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            this.NoteFailure(connection);
            return false;
        }
    }

    private async Task SettleAsync(Task<bool> fetch)
    {
        _ = await fetch.ConfigureAwait(false);
        Task lookups;
        lock (_lock)
        {
            lookups = _lookups;
        }

        await lookups.ConfigureAwait(false);
    }

    // A listing holds active members only, and only so many: the profile says what became of the others. An erased
    // member's profile has a blank name; anything but an answer proves nothing and ends the lookups of this refresh.
    private async Task LookUpAsync(int connection)
    {
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        while (true)
        {
            Guid memberId;
            lock (_lock)
            {
                if (connection != _connection || _lookupsLeft == 0 || this.NextLookupLocked() is not { } next)
                {
                    return;
                }

                memberId = next;
                _lookupsLeft--;
                if (_names?.ContainsKey(memberId) ?? false)
                {
                    _namedLookupsLeft--;
                }

                _lookedUp[memberId] = (_refresh, ++_lookupOrder);
            }

            OpStatus status;
            MemberProfileSnapshot? profile;
            try
            {
                (status, profile) = await _socket.GetMemberProfileAsync(memberId, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                status = OpStatus.Unavailable;
                profile = null;
            }

            bool answered = status == OpStatus.NotFound || (status == OpStatus.Ok && profile is not null);
            lock (_lock)
            {
                if (connection != _connection)
                {
                    return;
                }

                if (!answered)
                {
                    _lookupsLeft = 0;
                    return;
                }

                _ = _unlisted.Add(memberId);
            }

            if (status == OpStatus.NotFound)
            {
                this.Erase(memberId);
            }
            else
            {
                this.LearnProfile(memberId, profile!.DisplayName);
            }
        }
    }

    private Guid? NextLookupLocked()
    {
        Guid? next = null;
        long oldest = long.MaxValue;
        bool nextIsNamed = true;
        int equal = 0;
        foreach (Guid id in _wanted.Union(_names?.Keys ?? []))
        {
            if (id == _state.Account.MemberId || _erased.Contains(id) || (_listed?.Contains(id) ?? true))
            {
                continue;
            }

            (int Refresh, long Order) asked = _lookedUp.GetValueOrDefault(id, (-1, 0));
            bool named = _names?.ContainsKey(id) ?? false;

            // A member with no name at all goes before any re-check of a named one: something on screen may wait for
            // it. Within each kind the one that waited longest goes first.
            if (asked.Refresh == _refresh
                || (named && (_namedLookupsLeft == 0 || !nextIsNamed))
                || (named == nextIsNamed && asked.Order > oldest))
            {
                continue;
            }

            // Each of the ids that are equal so far ends up chosen with the same chance.
            equal = named != nextIsNamed || asked.Order < oldest ? 1 : equal + 1;
            oldest = asked.Order;
            nextIsNamed = named;
            if (_random.Next(equal) == 0)
            {
                next = id;
            }
        }

        return next;
    }

    // A failure of a lost connection says nothing about this one.
    private void NoteFailure(int connection)
    {
        lock (_lock)
        {
            _failed |= connection == _connection;
        }
    }

    private async Task<(bool Listed, IReadOnlyList<ConversationMemberItem> Members)> ListAsync(CancellationToken ct)
    {
        // One page of the largest size: the names of up to that many members cost one request. The rest are asked for
        // one by one, as senders turn up.
        MemberSearchSnapshot page = await _socket
            .SearchOrganizationMembersAsync(string.Empty, MemberSearchSnapshot.MaxPageSize, string.Empty, Guid.Empty, ct)
            .ConfigureAwait(false);
        if (page.Status != OpStatus.Ok)
        {
            return (false, []);
        }

        return (true, this.MapOthers(page.Members));
    }

    private List<ConversationMemberItem> MapOthers(IReadOnlyList<OrganizationMemberSnapshot>? members)
    {
        List<ConversationMemberItem> result = new(members?.Count ?? 0);
        for (int i = 0; i < (members?.Count ?? 0); i++)
        {
            OrganizationMemberSnapshot member = members![i];
            if (member.MemberId != _state.Account.MemberId)
            {
                result.Add(WorkspaceModelMapper.MapDirectoryMember(member));
            }
        }

        return result;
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
