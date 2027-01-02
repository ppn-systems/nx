// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Accounts;
using Nx.Socket.Omnichannel.Routing;
using Nx.Web.ViewModels.Screens.People;
using Nx.Web.ViewModels.Session;
using Nx.Web.ViewModels.Text;

namespace Nx.Web.ViewModels.Screens.Omnichannel;

/// <summary>One agent on <c>/availability</c>.</summary>
/// <param name="MemberId">The member.</param>
/// <param name="Name">Display name, or null when it is not known.</param>
/// <param name="State">The receive state.</param>
/// <param name="IsOnline">Whether the member was online at the last reading.</param>
/// <param name="Unreplied">Unanswered conversations at the last reading.</param>
/// <param name="Blocker">Why no new customer can be given, or none.</param>
/// <param name="OnNoList">True when every list was read and this member is on none of them.</param>
public sealed record AvailabilityRow(
    Guid MemberId,
    string? Name,
    AgentAvailability State,
    bool IsOnline,
    int Unreplied,
    AgentBlocker Blocker,
    bool OnNoList);

/// <summary>A channel account whose agent list the page can filter by.</summary>
public sealed record AvailabilityList(Guid ChannelAccountId, string Name);

/// <summary>Why a change needs a confirmation.</summary>
public enum AvailabilityRisk
{
    /// <summary>Nobody at all will be able to receive a new customer.</summary>
    Nobody,

    /// <summary>One channel account will have nobody.</summary>
    ListEmpty,

    /// <summary>The agent lists are not all read, so what is left cannot be told.</summary>
    Unknown,
}

/// <summary>The one state a row shows: the one that decides whether a new customer can be given.</summary>
public enum DutyState
{
    /// <summary>Online, allowed and not away.</summary>
    Ready,

    /// <summary>Allowed and not away, but not online.</summary>
    NotOnline,

    /// <summary>At the limit of unanswered conversations.</summary>
    Full,

    /// <summary>On no agent list, so nothing is shared to them.</summary>
    OnNoList,

    /// <summary>Marked away.</summary>
    Away,

    /// <summary>Locked by a manager.</summary>
    Locked,

    /// <summary>The account is not active.</summary>
    Inactive,
}

/// <summary>How a change for several ended.</summary>
/// <param name="Done">How many were changed.</param>
/// <param name="Failed">How many were not.</param>
public sealed record AvailabilityBulkResult(int Done, int Failed);

/// <summary>A change waiting for confirmation; <paramref name="ListName"/> names the channel account that would be left empty.</summary>
public sealed record AvailabilityChange(IReadOnlyList<Guid> Members, AgentAvailability State, AvailabilityRisk Risk, string? ListName = null);

/// <summary>
/// State of <c>/availability</c>: who can receive customers now. The availability list is one request; the agent lists
/// of the channel accounts are one request per account, sent one after another, and only for a channel manager.
/// </summary>
public sealed class AvailabilityScreen : IDisposable
{
    // Events that arrive while the lists are being read cause one more round, not one round each.
    private static readonly TimeSpan s_reread = TimeSpan.FromSeconds(1);

    private readonly ScreenCommand _command = new();
    private readonly Func<IRoutingSocketClient?> _routing;
    private readonly Func<IMemberSocketClient?> _members;
    private readonly Func<IChannelAccountSocketClient?> _accounts;
    private readonly Func<string, bool> _can;
    private readonly Func<Guid> _self;
    private readonly TimeProvider _time;

    private readonly Dictionary<Guid, AgentAvailabilitySnapshot> _agents = [];
    private readonly Dictionary<Guid, RoutingSettingsSnapshot> _settings = [];
    private readonly List<Dictionary<Guid, AgentAvailabilitySnapshot>> _inFlight = [];
    private readonly HashSet<Guid> _freshLists = [];
    private readonly HashSet<Guid> _changedLists = [];
    private readonly HashSet<Guid> _askedNames = [];
    private readonly Dictionary<Guid, string> _lookedUp = [];
    private readonly List<AvailabilityList> _lists = [];
    private readonly HashSet<Guid> _selected = [];

    private IRoutingSocketClient? _attached;
    private IDisposable? _availabilitySubscription;
    private IDisposable? _settingsSubscription;
    private PeriodicRefresh? _refresh;
    private Task? _listLoop;
    private int _generation;
    private bool _disposed;
    private bool _offline;
    private bool _readFailed;
    private bool _namesRefused;
    private MemberReading? _directory;
    private bool _listsRead;
    // Set while lists are read again; what the last reading said stands until this one has ended.
    private bool _listsDue;
    private Dictionary<Guid, RoutingSettingsSnapshot>? _shownSettings;
    private bool _firstReadingDone;
    // The reading that will end the list reading itself; 0 when none will.
    private int _listsOwner;

    /// <summary>Initializes the screen.</summary>
    public AvailabilityScreen(
        Func<IRoutingSocketClient?> routing,
        Func<IMemberSocketClient?> members,
        Func<IChannelAccountSocketClient?> accounts,
        Func<string, bool> can,
        Func<Guid> self,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(routing);
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(can);
        ArgumentNullException.ThrowIfNull(self);
        ArgumentNullException.ThrowIfNull(time);
        _routing = routing;
        _members = members;
        _accounts = accounts;
        _can = can;
        _self = self;
        _time = time;
    }

    /// <summary>Raised after any observable state change.</summary>
    public event Action? Changed;

    /// <summary>Gets a value indicating whether the first reading of the agents, their names or the agent lists is running.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets a value indicating whether the agents were read at least once.</summary>
    public bool IsLoaded { get; private set; }

    /// <summary>Gets a value indicating whether a change is in flight.</summary>
    public bool IsBusy => _command.IsBusy;

    /// <summary>Gets the error of the last reading of the agents, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Gets the error of the last change, or null.</summary>
    public string? ChangeErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether the connection is lost.</summary>
    public bool IsOffline => _offline;

    /// <summary>Gets a value indicating whether what is shown may no longer be true.</summary>
    public bool IsStale => _offline || _readFailed;

    /// <summary>Gets the time of the last successful reading of the agents.</summary>
    public DateTimeOffset ReadAt { get; private set; }

    /// <summary>Gets a value indicating whether names could not be read.</summary>
    public bool NamesUnavailable => this.IsLoaded && _directory is null;

    /// <summary>Gets a value indicating whether the member has no right to read names, so asking again cannot help.</summary>
    public bool NamesForbidden => _namesRefused || !_can(AdminPermissions.MemberRead);

    /// <summary>Gets a value indicating whether the list that was read leaves some agents without a name.</summary>
    public bool SomeNamesMissing
        => this.IsLoaded && _directory is not null && this.Rows.Any(static r => r.Name is null && r.Blocker != AgentBlocker.Inactive);

    /// <summary>Gets a value indicating whether a channel manager's agent lists are only partly read.</summary>
    public bool ListsIncomplete => this.IsLoaded && this.CanManage && !_listsRead && !_listsDue;

    /// <summary>Gets a value indicating whether the member manages channel accounts.</summary>
    public bool CanManage => _can(AdminPermissions.ChannelAccountManage);

    /// <summary>Gets the channel accounts whose agent list was read.</summary>
    public IReadOnlyList<AvailabilityList> Lists => _lists;

    /// <summary>Gets or sets the state filter; null shows every state.</summary>
    public DutyState? StateFilter { get; set; }

    /// <summary>Gets or sets the channel account filter; null shows everybody.</summary>
    public Guid? ListFilter { get; set; }

    /// <summary>Gets or sets the name search.</summary>
    public string Query { get; set; } = string.Empty;

    /// <summary>Gets the change waiting for confirmation, or null.</summary>
    public AvailabilityChange? Pending { get; private set; }

    /// <summary>Gets how many can receive a new customer now.</summary>
    public int ReadyCount => this.Counted().Count(static r => r.Blocker == AgentBlocker.None);

    /// <summary>Gets how many of <see cref="ReadyCount"/> are online.</summary>
    public int ReadyOnlineCount => this.Counted().Count(static r => r.Blocker == AgentBlocker.None && r.IsOnline);

    /// <summary>Gets the members ticked for a change for several that a change can still reach.</summary>
    public IReadOnlyList<Guid> Selected => [.. this.Rows.Where(r => _selected.Contains(r.MemberId) && this.ChoicesFor(r).Count > 0).Select(static r => r.MemberId)];

    /// <summary>Gets how the last change for several ended, or null.</summary>
    public AvailabilityBulkResult? BulkResult { get; private set; }

    /// <summary>Returns whether <paramref name="memberId"/> is ticked.</summary>
    public bool IsSelected(Guid memberId) => _selected.Contains(memberId);

    /// <summary>Returns the one state of a row.</summary>
    public static DutyState StateOf(AvailabilityRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        // What a person set wins over what was counted; somebody on no list is said so before being full or away from the screen.
        return row.Blocker switch
        {
            AgentBlocker.Inactive => DutyState.Inactive,
            AgentBlocker.Locked => DutyState.Locked,
            AgentBlocker.Away => DutyState.Away,
            AgentBlocker.Full => row.OnNoList ? DutyState.OnNoList : DutyState.Full,
            AgentBlocker.Offline => row.OnNoList ? DutyState.OnNoList : DutyState.NotOnline,
            AgentBlocker.None => row.OnNoList ? DutyState.OnNoList : row.IsOnline ? DutyState.Ready : DutyState.NotOnline,
            _ => throw new InvalidOperationException("Unknown blocker " + row.Blocker),
        };
    }

    /// <summary>Returns how many rows have <paramref name="state"/>.</summary>
    public int CountOf(DutyState state) => this.Rows.Count(r => StateOf(r) == state);

    /// <summary>Ticks or unticks a member for a change for several.</summary>
    public void Select(Guid memberId, bool selected)
    {
        _ = selected ? _selected.Add(memberId) : _selected.Remove(memberId);
        this.BulkResult = null;
        this.RaiseChanged();
    }

    /// <summary>Unticks everybody.</summary>
    public void ClearSelection()
    {
        _selected.Clear();
        this.BulkResult = null;
        this.RaiseChanged();
    }

    /// <summary>Gets a value indicating whether the reading is current and nobody can receive customers.</summary>
    public bool NobodyReady => this.IsLoaded && !this.IsLoading && !this.IsStale && this.ReadyCount == 0;

    /// <summary>Gets every agent, those who need attention first.</summary>
    public IReadOnlyList<AvailabilityRow> Rows
        => [.. _agents.Values
            .Select(this.ToRow)
            .OrderBy(Urgency)
            .ThenByDescending(static r => r.Unreplied)
            .ThenBy(static r => VietnameseText.Fold(r.Name), StringComparer.Ordinal)
            .ThenBy(static r => r.MemberId)];

    /// <summary>
    /// Gets the state the rows are narrowed to: none while the reading may be old and the chosen state depends on who was
    /// online at it, because the list would go on saying who that was.
    /// </summary>
    public DutyState? ActiveStateFilter => this.IsStale && this.StateFilter is { } state && SaysWhoIsOnline(state) ? null : this.StateFilter;

    /// <summary>Tells whether a state is read from who is online, so that an old reading may not show it.</summary>
    public static bool SaysWhoIsOnline(DutyState state) => state is DutyState.Ready or DutyState.NotOnline or DutyState.Full;

    /// <summary>Gets <see cref="Rows"/> narrowed by the filters.</summary>
    public IReadOnlyList<AvailabilityRow> VisibleRows
    {
        get
        {
            string query = VietnameseText.FoldQuery(this.Query);
            HashSet<Guid>? onList = this.ListFilter is { } id && _settings.TryGetValue(id, out RoutingSettingsSnapshot? list)
                ? [.. list.Agents.Select(static a => a.MemberId)]
                : null;
            DutyState? state = this.ActiveStateFilter;
            return [.. this.Rows.Where(r =>
                (state is null || StateOf(r) == state)
                && (onList is null || onList.Contains(r.MemberId))
                && VietnameseText.ContainsPrefolded(VietnameseText.Fold(r.Name), query))];
        }
    }

    /// <summary>Gets the text of an empty table: filters that match nobody are not an organization without agents.</summary>
    public string EmptyKey => this.Query.Trim().Length > 0 || this.ActiveStateFilter is not null || this.ListFilter is not null
        ? "Availability_Empty"
        : "Availability_NoAgents";

    /// <summary>Returns the states the member may give this agent.</summary>
    public IReadOnlyList<AgentAvailability> ChoicesFor(AvailabilityRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (this.IsStale || row.Blocker == AgentBlocker.Inactive || !_can(AdminPermissions.ConversationRead))
        {
            return [];
        }

        if (this.CanManage)
        {
            return [.. Enum.GetValues<AgentAvailability>().Where(s => s != row.State)];
        }

        if (row.MemberId != _self() || row.State == AgentAvailability.Locked)
        {
            return [];
        }

        return [row.State == AgentAvailability.Available ? AgentAvailability.Away : AgentAvailability.Available];
    }

    /// <summary>Returns whether the signed-in member is locked out of lifting this row's lock.</summary>
    public bool CannotLiftOwnLock(AvailabilityRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.State == AgentAvailability.Locked && row.MemberId == _self() && !this.CanManage;
    }

    /// <summary>Reads everything again and (re)subscribes to changes.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        IRoutingSocketClient? routing = _routing();
        if (routing is null)
        {
            return;
        }

        this.Attach(routing);
        int generation = ++_generation;
        this.IsLoading = !_firstReadingDone;
        this.ErrorKey = null;
        this.Pending = null;
        this.RaiseChanged();
        bool read = await this.ReadAgentsAsync(routing, generation, ct).ConfigureAwait(false);
        if (generation != _generation)
        {
            return;
        }

        if (read)
        {
            this.RaiseChanged();
            // What was read before stays on screen, but every list counts as unread until it is read again.
            _freshLists.Clear();
            _listsDue = true;
            _listsOwner = generation;
            _shownSettings ??= new(_settings);
            _askedNames.Clear();
            _lookedUp.Clear();
            await this.ReadRestAsync(true, generation, ct).ConfigureAwait(false);
            if (generation != _generation)
            {
                return;
            }

            _firstReadingDone = true;
        }

        this.IsLoading = false;
        this.RaiseChanged();
    }

    /// <summary>Reads again only what is missing.</summary>
    public async Task RetryAsync(CancellationToken ct = default)
    {
        IRoutingSocketClient? routing = _routing();
        if (routing is null)
        {
            return;
        }

        if (!this.IsLoaded || _readFailed)
        {
            await this.LoadAsync(ct).ConfigureAwait(false);
            return;
        }

        await this.ReadRestAsync(_directory is null, _generation, ct).ConfigureAwait(false);
    }

    /// <summary>Reads the agents and their names: online state and unanswered counts send no event.</summary>
    public async Task RefreshAsync(CancellationToken ct = default)
    {
        IRoutingSocketClient? routing = _routing();
        if (routing is null || _offline || _inFlight.Count > 0 || !this.IsLoaded)
        {
            return;
        }

        int generation = _generation;
        if (await this.ReadAgentsAsync(routing, generation, ct).ConfigureAwait(false))
        {
            // Somebody may have been disabled since the names were read.
            await this.TryReadNamesAsync(generation, ct).ConfigureAwait(false);
        }

        this.RaiseChanged();
    }

    /// <summary>Records that the connection was lost or is back; what was read stays stale until it is read again.</summary>
    public void SetOffline(bool offline)
    {
        if (offline == _offline)
        {
            return;
        }

        _offline = offline;
        if (offline)
        {
            _readFailed = this.IsLoaded;
            this.Pending = null;
        }

        this.RaiseChanged();
    }

    /// <summary>Changes a state, or asks for confirmation first when it would leave nobody to receive customers.</summary>
    public async Task<bool> RequestChangeAsync(Guid memberId, AgentAvailability state, CancellationToken ct = default)
    {
        AvailabilityRow? row = this.Rows.FirstOrDefault(r => r.MemberId == memberId);
        if (row is null || this.IsBusy || !this.ChoicesFor(row).Contains(state))
        {
            return false;
        }

        this.BulkResult = null;
        if (this.RiskOf([memberId], state) is { } risk)
        {
            this.Pending = risk;
            this.RaiseChanged();
            return false;
        }

        return await this.SendAsync(memberId, state, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Changes every ticked member who can be given <paramref name="state"/>, one request each, after one confirmation
    /// for the whole set. True when at least one was changed and none failed.
    /// </summary>
    public async Task<bool> RequestBulkAsync(AgentAvailability state, CancellationToken ct = default)
    {
        HashSet<Guid> ticked = [.. this.Selected];
        List<Guid> targets = [.. this.Rows.Where(r => ticked.Contains(r.MemberId) && this.ChoicesFor(r).Contains(state)).Select(static r => r.MemberId)];
        if (targets.Count == 0 || this.IsBusy)
        {
            return false;
        }

        this.BulkResult = null;
        if (this.RiskOf(targets, state) is { } risk)
        {
            this.Pending = risk;
            this.RaiseChanged();
            return false;
        }

        return await this.SendAllAsync(targets, state, ct).ConfigureAwait(false);
    }

    /// <summary>Sends the confirmed change.</summary>
    public async Task<bool> ConfirmAsync(CancellationToken ct = default)
    {
        if (this.Pending is not { } change)
        {
            return false;
        }

        bool ok = change.Members.Count == 1
            ? await this.SendAsync(change.Members[0], change.State, ct).ConfigureAwait(false)
            : await this.SendAllAsync(change.Members, change.State, ct).ConfigureAwait(false);
        this.Pending = null;
        this.RaiseChanged();
        return ok;
    }

    /// <summary>Drops the change waiting for confirmation.</summary>
    public void CancelPending()
    {
        this.Pending = null;
        this.RaiseChanged();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _generation++;
        _disposed = true;
        _refresh?.Dispose();
        _refresh = null;
        _availabilitySubscription?.Dispose();
        _settingsSubscription?.Dispose();
        _attached = null;
    }

    private static int Urgency(AvailabilityRow row)
    {
        if (row.Blocker == AgentBlocker.None)
        {
            return row.IsOnline ? 6 : row.Unreplied > 0 ? 1 : 5;
        }

        if (row.Unreplied > 0)
        {
            return 0;
        }

        return row.Blocker == AgentBlocker.Locked ? 2 : row.Blocker == AgentBlocker.Away ? 3 : 4;
    }

    private AvailabilityRow ToRow(AgentAvailabilitySnapshot agent)
    {
        string? name = _directory?.NameOf(agent.MemberId);
        bool active = _directory?.IsInactive(agent.MemberId) != true;
        Dictionary<Guid, RoutingSettingsSnapshot> settings = _shownSettings ?? _settings;
        List<RoutingSettingsSnapshot> on = [.. settings.Values.Where(s => s.Agents.Any(a => a.MemberId == agent.MemberId))];
        // An empty list that shares by itself gives nobody anything; an empty manual one leaves everybody free to take it.
        bool openList = settings.Values.Any(static s => s.Agents.Count == 0 && !AgentReadiness.AssignsAutomatically(s));
        return new AvailabilityRow(
            agent.MemberId,
            name,
            agent.Availability,
            agent.IsOnline,
            agent.Unreplied,
            AgentReadiness.Of(agent, active, on),
            _listsRead && settings.Count > 0 && !openList && on.Count == 0);
    }

    private async Task<bool> SendAllAsync(IReadOnlyList<Guid> members, AgentAvailability state, CancellationToken ct)
    {
        int done = 0;
        string? failure = null;
        foreach (Guid memberId in members)
        {
            if (await this.SendAsync(memberId, state, ct).ConfigureAwait(false))
            {
                done++;
                _ = _selected.Remove(memberId);
            }
            else
            {
                failure = this.ChangeErrorKey ?? failure;
            }
        }

        // The members that failed stay ticked, and the reason of the last one stays on screen.
        this.ChangeErrorKey = failure;
        this.BulkResult = new AvailabilityBulkResult(done, members.Count - done);
        this.RaiseChanged();
        return done > 0 && done == members.Count;
    }

    private AvailabilityChange? RiskOf(IReadOnlyList<Guid> members, AgentAvailability state)
    {
        if (state == AgentAvailability.Available)
        {
            return null;
        }

        // A change is judged by what is known now: while the lists are read again, that is not yet enough.
        if (this.CanManage && (!_listsRead || _listsDue))
        {
            return new AvailabilityChange(members, state, AvailabilityRisk.Unknown);
        }

        List<AvailabilityRow> ready = [.. this.Counted().Where(static r => r.Blocker == AgentBlocker.None)];
        if (ready.Count > 0 && ready.All(r => members.Contains(r.MemberId)))
        {
            return new AvailabilityChange(members, state, AvailabilityRisk.Nobody);
        }

        foreach (AvailabilityList list in _lists)
        {
            if (_settings.TryGetValue(list.ChannelAccountId, out RoutingSettingsSnapshot? settings))
            {
                List<AvailabilityRow> here = [.. ready.Count == 0 ? [] : this.Rows.Where(r => this.Receives(r, settings))];
                if (here.Count > 0 && here.All(r => members.Contains(r.MemberId)))
                {
                    return new AvailabilityChange(members, state, AvailabilityRisk.ListEmpty, list.Name);
                }
            }
        }

        return null;
    }

    private bool Receives(AvailabilityRow row, RoutingSettingsSnapshot list)
    {
        bool named = list.Agents.Count == 0
            ? !AgentReadiness.AssignsAutomatically(list)
            : list.Agents.Any(a => a.MemberId == row.MemberId);
        return named
            && AgentReadiness.Of(_agents[row.MemberId], _directory?.IsInactive(row.MemberId) != true, [list]) == AgentBlocker.None;
    }

    // The server lists the caller too, on a list or not: once every list is read, somebody on none does not count.
    private IEnumerable<AvailabilityRow> Counted() => this.Rows.Where(static r => !r.OnNoList);

    private async Task<bool> ReadAgentsAsync(IRoutingSocketClient routing, int generation, CancellationToken ct)
    {
        string? error;
        Dictionary<Guid, AgentAvailabilitySnapshot> pushed = [];
        _inFlight.Add(pushed);
        try
        {
            ListAgentAvailabilityOutcome outcome = await routing.ListAgentAvailabilityAsync(ct).ConfigureAwait(false);
            if (generation != _generation)
            {
                return false;
            }

            if (outcome.IsOk)
            {
                _agents.Clear();
                foreach (AgentAvailabilitySnapshot agent in outcome.Agents)
                {
                    _agents[agent.MemberId] = agent;
                }

                // A change pushed while the reply travelled is newer than the reply.
                foreach (AgentAvailabilitySnapshot agent in pushed.Values)
                {
                    _agents[agent.MemberId] = agent;
                }

                this.IsLoaded = true;
                this.ReadAt = _time.GetUtcNow();
                this.ErrorKey = null;
                _readFailed = false;
                return true;
            }

            error = ScreenErrors.ForStatus(outcome.Status);
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            error = ScreenErrors.ForException(ex);
        }
        finally
        {
            _ = _inFlight.Remove(pushed);
        }

        if (generation == _generation)
        {
            this.ErrorKey = error;
            _readFailed = this.IsLoaded;
        }

        return false;
    }

    private async Task ReadRestAsync(bool names, int generation, CancellationToken ct)
    {
        if (names)
        {
            await this.TryReadNamesAsync(generation, ct).ConfigureAwait(false);
        }

        if (this.CanManage && (!_listsRead || _listsDue))
        {
            await this.ReadListsAsync(ct).ConfigureAwait(false);
            if (generation == _generation && _listsDue)
            {
                // The reading ended without every list.
                this.EndListReading(false);
            }
        }

        if (generation == _generation)
        {
            _listsOwner = 0;
            this.RaiseChanged();
        }
    }

    private async Task TryReadNamesAsync(int generation, CancellationToken ct)
    {
        IMemberSocketClient? members = _members();
        if (members is null || !_can(AdminPermissions.MemberRead))
        {
            return;
        }

        OpStatus status;
        try
        {
            MemberReading reading = await MemberReading.ReadAsync(members, _can, ct).ConfigureAwait(false);
            status = reading.Status;
            if (status == OpStatus.Ok)
            {
                await reading.NameMissingAsync(members, [.. _agents.Keys], _lookedUp, ct).ConfigureAwait(false);
            }

            if (status == OpStatus.Ok && generation == _generation)
            {
                _directory = reading;
                this.RaiseChanged();
            }
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            // The names that were read stay; with none, the notice keeps its retry.
            status = ScreenErrors.IsForbidden(ex) ? OpStatus.Forbidden : OpStatus.Fault;
        }

        _namesRefused = status == OpStatus.Forbidden;
    }

    // One loop whatever asks: a caller that finds it running awaits the same one.
    private Task ReadListsAsync(CancellationToken ct)
        => _listLoop is { IsCompleted: false } running ? running : _listLoop = this.RunListLoopAsync(ct);

    private async Task RunListLoopAsync(CancellationToken ct)
    {
        try
        {
            while (await this.ReadListsOnceAsync(ct).ConfigureAwait(false))
            {
                await Task.Delay(s_reread, _time, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            // What was not read gets its "incomplete" notice and its retry.
        }

        // A round that a changed list started has nobody else to say that it failed.
        if (_listsDue && _listsOwner != _generation)
        {
            this.EndListReading(false);
            this.RaiseChanged();
        }
    }

    // True when something changed while this round was reading, so another round is due.
    private async Task<bool> ReadListsOnceAsync(CancellationToken ct)
    {
        IChannelAccountSocketClient? accounts = _accounts();
        IRoutingSocketClient? routing = _routing();
        if (_disposed || _offline || accounts is null || routing is null)
        {
            return false;
        }

        int generation = _generation;
        _changedLists.Clear();
        ListChannelAccountsOutcome outcome = await accounts.ListChannelAccountsAsync(ct).ConfigureAwait(false);
        if (!outcome.IsOk)
        {
            return false;
        }

        // A disconnected account brings no customers, so its list receives nobody.
        List<ChannelAccountSnapshot> live = [.. outcome.Accounts.Where(static a => a.State != ChannelAccountState.Disabled)];
        foreach (Guid gone in _settings.Keys.Where(id => live.All(a => a.ChannelAccountId != id)).ToList())
        {
            _ = _settings.Remove(gone);
            _ = _lists.RemoveAll(l => l.ChannelAccountId == gone);
        }

        foreach (ChannelAccountSnapshot account in live)
        {
            Guid id = account.ChannelAccountId;
            if (_freshLists.Contains(id))
            {
                continue;
            }

            if (_disposed || _offline)
            {
                return false;
            }

            _ = _changedLists.Remove(id);
            GetRoutingSettingsOutcome settings = await routing.GetRoutingSettingsAsync(id, ct).ConfigureAwait(false);
            if (!settings.IsOk)
            {
                // Typically the rate limit: stop, and let the retry ask for the rest.
                return false;
            }

            _settings[id] = settings.Settings;
            _ = _lists.RemoveAll(l => l.ChannelAccountId == id);
            _lists.Add(new AvailabilityList(id, account.DisplayName));
            if (!_changedLists.Contains(id) && generation == _generation)
            {
                _ = _freshLists.Add(id);
            }

            this.RaiseChanged();
        }

        if (generation != _generation || _changedLists.Count > 0)
        {
            return true;
        }

        this.EndListReading(true);
        this.RaiseChanged();
        return false;
    }

    private async Task<bool> SendAsync(Guid memberId, AgentAvailability state, CancellationToken ct)
    {
        IRoutingSocketClient? routing = _routing();
        if (routing is null)
        {
            return false;
        }

        bool ok = await _command.RunAsync(
            () => routing.SetAgentAvailabilityAsync(memberId, state, ct),
            k => this.ChangeErrorKey = k,
            ct,
            static status => status == OpStatus.Forbidden
                ? "Availability_Error_Forbidden"
                : status == OpStatus.NotFound ? "Availability_Error_MemberGone" : ScreenErrors.ForStatus(status),
            this.RaiseChanged).ConfigureAwait(false);
        if (ok && _agents.TryGetValue(memberId, out AgentAvailabilitySnapshot? agent))
        {
            _agents[memberId] = agent with { Availability = state };
        }
        else if (!ok)
        {
            // A refusal usually means the row changed under us.
            await this.RefreshAsync(ct).ConfigureAwait(false);
        }

        this.RaiseChanged();
        return ok;
    }

    private void Attach(IRoutingSocketClient routing)
    {
        _refresh ??= new PeriodicRefresh(_time, () => this.RefreshAsync());
        if (ReferenceEquals(routing, _attached))
        {
            return;
        }

        _availabilitySubscription?.Dispose();
        _settingsSubscription?.Dispose();
        _attached = routing;
        _availabilitySubscription = routing.SubscribeAgentAvailabilityChanged(this.OnAgentChanged);
        _settingsSubscription = routing.SubscribeRoutingSettingsChanged(this.OnListChanged);
    }

    private void OnAgentChanged(AgentAvailabilitySnapshot agent)
    {
        _agents[agent.MemberId] = agent;
        foreach (Dictionary<Guid, AgentAvailabilitySnapshot> pushed in _inFlight)
        {
            pushed[agent.MemberId] = agent;
        }

        // Somebody the member list did not know: ask once for this id.
        if (_directory is not null && _directory.NameOf(agent.MemberId) is null && _askedNames.Add(agent.MemberId))
        {
            _ = this.TryReadNamesAsync(_generation, CancellationToken.None);
        }

        this.RaiseChanged();
    }

    private void OnListChanged(Guid channelAccountId)
    {
        if (!this.CanManage)
        {
            return;
        }

        // Known or not: a new account's list, and one being read right now, must be read again.
        _ = _freshLists.Remove(channelAccountId);
        _ = _changedLists.Add(channelAccountId);
        // A whole answer stands while it is read again; one with a list missing keeps saying so.
        if (_listsRead)
        {
            _listsDue = true;
            _shownSettings ??= new(_settings);
        }

        this.RaiseChanged();
        _ = this.ReadListsAsync(CancellationToken.None);
    }

    private void EndListReading(bool complete)
    {
        _listsRead = complete;
        _listsDue = false;
        _shownSettings = null;
    }

    private void RaiseChanged() => this.Changed?.Invoke();
}
