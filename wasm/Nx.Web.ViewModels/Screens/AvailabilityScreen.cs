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
using Nx.Socket.Abstractions;
using Nx.Socket.Omnichannel;
using Nx.Web.ViewModels.Session;
using Nx.Web.ViewModels.Text;

namespace Nx.Web.ViewModels.Screens;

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

/// <summary>A change waiting for the member to confirm that nobody will be left to receive customers.</summary>
public sealed record AvailabilityChange(Guid MemberId, AgentAvailability State);

/// <summary>
/// State of <c>/availability</c>: who can receive customers now. The availability list is one request; the agent lists
/// of the channel accounts are one request per account, sent one after another, and only for a channel manager.
/// </summary>
public sealed class AvailabilityScreen : IDisposable
{
    private static readonly TimeSpan s_poll = TimeSpan.FromSeconds(60);

    private readonly ScreenCommand _command = new();
    private readonly Func<IRoutingSocketClient?> _routing;
    private readonly Func<IMemberSocketClient?> _members;
    private readonly Func<IChannelAccountSocketClient?> _accounts;
    private readonly Func<string, bool> _can;
    private readonly Func<Guid> _self;
    private readonly TimeProvider _time;

    private readonly Dictionary<Guid, AgentAvailabilitySnapshot> _agents = [];
    private readonly Dictionary<Guid, RoutingSettingsSnapshot> _settings = [];
    private readonly Dictionary<Guid, AgentAvailabilitySnapshot> _pushed = [];
    private readonly List<AvailabilityList> _lists = [];

    private IRoutingSocketClient? _attached;
    private IDisposable? _availabilitySubscription;
    private IDisposable? _settingsSubscription;
    private ITimer? _pollTimer;
    private int _generation;
    private bool _reading;
    private bool _offline;
    private bool _readFailed;
    private bool _namesRead;
    private MemberReading? _directory;
    private bool _listsRead;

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

    /// <summary>Gets a value indicating whether the first reading is running.</summary>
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
    public bool NamesUnavailable => this.IsLoaded && !_namesRead;

    /// <summary>Gets a value indicating whether the list that was read leaves some agents without a name.</summary>
    public bool SomeNamesMissing
        => this.IsLoaded && _namesRead && this.Rows.Any(static r => r.Name is null && r.Blocker != AgentBlocker.Inactive);

    /// <summary>Gets a value indicating whether a channel manager's agent lists are only partly read.</summary>
    public bool ListsIncomplete => this.IsLoaded && this.CanManage && !_listsRead;

    /// <summary>Gets a value indicating whether the member manages channel accounts.</summary>
    public bool CanManage => _can(AdminPermissions.ChannelAccountManage);

    /// <summary>Gets the channel accounts whose agent list was read.</summary>
    public IReadOnlyList<AvailabilityList> Lists => _lists;

    /// <summary>Gets or sets the state filter; null shows every state.</summary>
    public AgentAvailability? StateFilter { get; set; }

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

    /// <summary>Gets a value indicating whether the reading is current and nobody can receive customers.</summary>
    public bool NobodyReady => this.IsLoaded && !this.IsStale && this.ReadyCount == 0;

    /// <summary>Gets every agent, those who need attention first.</summary>
    public IReadOnlyList<AvailabilityRow> Rows
        => [.. _agents.Values
            .Select(this.ToRow)
            .OrderBy(Urgency)
            .ThenByDescending(static r => r.Unreplied)
            .ThenBy(static r => VietnameseText.Fold(r.Name), StringComparer.Ordinal)
            .ThenBy(static r => r.MemberId)];

    /// <summary>Gets <see cref="Rows"/> narrowed by the filters.</summary>
    public IReadOnlyList<AvailabilityRow> VisibleRows
    {
        get
        {
            string query = VietnameseText.FoldQuery(this.Query);
            HashSet<Guid>? onList = this.ListFilter is { } id && _settings.TryGetValue(id, out RoutingSettingsSnapshot? list)
                ? [.. list.Agents.Select(static a => a.MemberId)]
                : null;
            return [.. this.Rows.Where(r =>
                (this.StateFilter is null || r.State == this.StateFilter)
                && (onList is null || onList.Contains(r.MemberId))
                && VietnameseText.ContainsPrefolded(VietnameseText.Fold(r.Name), query))];
        }
    }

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
        this.IsLoading = !this.IsLoaded;
        this.ErrorKey = null;
        this.Pending = null;
        this.RaiseChanged();
        bool read = await this.ReadAgentsAsync(routing, generation, ct).ConfigureAwait(false);
        if (generation != _generation)
        {
            return;
        }

        this.IsLoading = false;
        this.RaiseChanged();
        if (read)
        {
            _namesRead = false;
            _listsRead = false;
            await this.ReadRestAsync(routing, generation, ct).ConfigureAwait(false);
        }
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

        await this.ReadRestAsync(routing, _generation, ct).ConfigureAwait(false);
    }

    /// <summary>Reads the agents only: online state and unanswered counts send no event.</summary>
    public async Task RefreshAsync(CancellationToken ct = default)
    {
        IRoutingSocketClient? routing = _routing();
        if (routing is null || _offline || _reading || !this.IsLoaded)
        {
            return;
        }

        _ = await this.ReadAgentsAsync(routing, _generation, ct).ConfigureAwait(false);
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

        List<AvailabilityRow> ready = [.. this.Counted().Where(static r => r.Blocker == AgentBlocker.None)];
        if (state != AgentAvailability.Available && ready.Count == 1 && ready[0].MemberId == memberId)
        {
            this.Pending = new AvailabilityChange(memberId, state);
            this.RaiseChanged();
            return false;
        }

        return await this.SendAsync(memberId, state, ct).ConfigureAwait(false);
    }

    /// <summary>Sends the confirmed change.</summary>
    public async Task<bool> ConfirmAsync(CancellationToken ct = default)
    {
        if (this.Pending is not { } change)
        {
            return false;
        }

        bool ok = await this.SendAsync(change.MemberId, change.State, ct).ConfigureAwait(false);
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
        _pollTimer?.Dispose();
        _pollTimer = null;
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
        List<RoutingSettingsSnapshot> on = [.. _settings.Values.Where(s => s.Agents.Any(a => a.MemberId == agent.MemberId))];
        bool anyList = _settings.Values.Any(static s => s.Agents.Count > 0);
        return new AvailabilityRow(
            agent.MemberId,
            name,
            agent.Availability,
            agent.IsOnline,
            agent.Unreplied,
            AgentReadiness.Of(agent, !_namesRead || !_directory!.IsInactive(agent.MemberId), on),
            _listsRead && anyList && on.Count == 0);
    }

    // The server lists the caller too, on a list or not: once every list is read, somebody on none does not count.
    private IEnumerable<AvailabilityRow> Counted() => this.Rows.Where(static r => !r.OnNoList);

    private async Task<bool> ReadAgentsAsync(IRoutingSocketClient routing, int generation, CancellationToken ct)
    {
        string? error;
        _reading = true;
        _pushed.Clear();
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
                foreach (AgentAvailabilitySnapshot agent in _pushed.Values)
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
            _reading = false;
        }

        if (generation == _generation)
        {
            this.ErrorKey = error;
            _readFailed = this.IsLoaded;
        }

        return false;
    }

    private async Task ReadRestAsync(IRoutingSocketClient routing, int generation, CancellationToken ct)
    {
        try
        {
            if (!_namesRead)
            {
                await this.ReadNamesAsync(generation, ct).ConfigureAwait(false);
            }

            if (this.CanManage && !_listsRead)
            {
                await this.ReadListsAsync(routing, generation, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            // What was not read keeps its "incomplete" notice and its retry.
        }

        if (generation == _generation)
        {
            this.RaiseChanged();
        }
    }

    private async Task ReadNamesAsync(int generation, CancellationToken ct)
    {
        IMemberSocketClient? members = _members();
        if (members is null || !_can(AdminPermissions.MemberRead))
        {
            return;
        }

        MemberReading reading = await MemberReading.ReadAsync(members, _can, ct).ConfigureAwait(false);
        if (reading.Status != OpStatus.Ok || generation != _generation)
        {
            return;
        }

        _directory = reading;
        _namesRead = true;
        this.RaiseChanged();
    }

    private async Task ReadListsAsync(IRoutingSocketClient routing, int generation, CancellationToken ct)
    {
        IChannelAccountSocketClient? accounts = _accounts();
        if (accounts is null)
        {
            return;
        }

        ListChannelAccountsOutcome outcome = await accounts.ListChannelAccountsAsync(ct).ConfigureAwait(false);
        if (!outcome.IsOk || generation != _generation)
        {
            return;
        }

        // A disconnected account brings no customers, so its list receives nobody.
        List<ChannelAccountSnapshot> live = [.. outcome.Accounts.Where(static a => a.State != ChannelAccountState.Disabled)];
        foreach (Guid gone in _settings.Keys.Where(id => live.All(a => a.ChannelAccountId != id)).ToList())
        {
            _ = _settings.Remove(gone);
            _ = _lists.RemoveAll(l => l.ChannelAccountId == gone);
        }

        HashSet<Guid> done = [.. _lists.Select(static l => l.ChannelAccountId)];
        foreach (ChannelAccountSnapshot account in live)
        {
            if (done.Contains(account.ChannelAccountId) && _settings.ContainsKey(account.ChannelAccountId))
            {
                continue;
            }

            GetRoutingSettingsOutcome settings = await routing.GetRoutingSettingsAsync(account.ChannelAccountId, ct).ConfigureAwait(false);
            if (!settings.IsOk || generation != _generation)
            {
                // Typically the rate limit: stop, and let the retry ask for the rest.
                return;
            }

            _settings[account.ChannelAccountId] = settings.Settings;
            _ = _lists.RemoveAll(l => l.ChannelAccountId == account.ChannelAccountId);
            _lists.Add(new AvailabilityList(account.ChannelAccountId, account.DisplayName));
            this.RaiseChanged();
        }

        _listsRead = true;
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
        _pollTimer ??= _time.CreateTimer(_ => _ = this.RefreshAsync(), null, s_poll, s_poll);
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
        if (_reading)
        {
            _pushed[agent.MemberId] = agent;
        }

        this.RaiseChanged();
    }

    private void OnListChanged(Guid channelAccountId)
    {
        if (!_settings.Remove(channelAccountId))
        {
            return;
        }

        _listsRead = false;
        if (_routing() is { } routing)
        {
            _ = this.ReadRestAsync(routing, _generation, CancellationToken.None);
        }
    }

    private void RaiseChanged() => this.Changed?.Invoke();
}
