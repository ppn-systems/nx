// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Routing;
using Nx.Web.ViewModels.Screens.People;

namespace Nx.Web.ViewModels.Screens.Omnichannel;

/// <summary>One editable row of the routing pool.</summary>
public sealed class RoutingAgentRow
{
    /// <summary>Initializes a row.</summary>
    public RoutingAgentRow(Guid memberId, int weight)
    {
        this.MemberId = memberId;
        this.Weight = weight;
    }

    /// <summary>Gets the member.</summary>
    public Guid MemberId { get; }

    /// <summary>Gets or sets the weight (1..100).</summary>
    public int Weight { get; set; }
}

/// <summary>
/// State of <c>/channels/{id}/routing</c>: edits the routing mode and the agent pool of one channel account.
/// A setting the chosen mode does not use keeps what was typed here and goes back to the server as it was loaded.
/// </summary>
public sealed class RoutingScreen : IDisposable
{
    /// <summary>Highest accepted weight.</summary>
    public const int MaxWeight = 100;

    /// <summary>Highest accepted value of <see cref="MaxUnrepliedPerAgent"/>.</summary>
    public const int MaxUnrepliedLimit = 10_000;

    /// <summary>Highest accepted pool size.</summary>
    public const int MaxAgents = RoutingSettingsWire.MaxAgents;

    private static readonly TimeSpan s_selfEcho = TimeSpan.FromSeconds(3);

    private readonly ScreenCommand _command = new();
    private readonly Func<IRoutingSocketClient?> _client;
    private readonly Func<IMemberSocketClient?> _identity;
    private readonly Func<string, bool> _can;
    private readonly Guid _channelAccountId;
    private readonly TimeProvider _time;
    private readonly List<RoutingAgentRow> _agents = [];
    private readonly Dictionary<Guid, AgentAvailabilitySnapshot> _availability = [];

    private IRoutingSocketClient? _attached;
    private IDisposable? _subscription;
    private IDisposable? _availabilitySubscription;
    private readonly Dictionary<Guid, string> _known = [];
    private MemberReading? _directory;
    private PeriodicRefresh? _refresh;
    private Dictionary<Guid, AgentAvailabilitySnapshot>? _pushed;
    private bool _offline;
    private DateTimeOffset _savedAt = DateTimeOffset.MinValue;

    /// <summary>Initializes the screen.</summary>
    /// <param name="omni">Accessor of the routing client.</param>
    /// <param name="identity">Accessor of the member client (member names).</param>
    /// <param name="channelAccountId">The account being configured.</param>
    /// <param name="time">Time source (own-save echo detection); defaults to the system clock.</param>
    /// <param name="can">Permission check (which member list to read); defaults to none.</param>
    public RoutingScreen(
        Func<IRoutingSocketClient?> omni,
        Func<IMemberSocketClient?> identity,
        Guid channelAccountId,
        TimeProvider? time = null,
        Func<string, bool>? can = null)
    {
        ArgumentNullException.ThrowIfNull(omni);
        ArgumentNullException.ThrowIfNull(identity);
        _client = omni;
        _identity = identity;
        _can = can ?? (static _ => false);
        _channelAccountId = channelAccountId;
        _time = time ?? TimeProvider.System;
        this.Search = new MemberSearch(identity, _time);
        this.Search.Changed += this.RaiseChanged;
    }

    /// <summary>Raised after any observable state change.</summary>
    public event Action? Changed;

    /// <summary>Gets the snapshot as loaded from the server, or null.</summary>
    public RoutingSettingsSnapshot? Loaded { get; private set; }

    /// <summary>Gets a value indicating whether the settings are loading.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets a value indicating whether a save is in flight.</summary>
    public bool IsBusy => _command.IsBusy;

    /// <summary>Gets the localization key of the last error, or null.</summary>
    public string? ErrorKey
    {
        get;
        private set
        {
            field = value;
            this.FieldInError = FormField.None;
            this.CanRetryLoad = true;
        }
    }

    /// <summary>Gets a value indicating whether asking again can help after a failed load: not for a refused right or a removed account.</summary>
    public bool CanRetryLoad { get; private set; } = true;

    /// <summary>Gets the field <see cref="ErrorKey"/> is about.</summary>
    public FormField FieldInError { get; private set; }

    /// <summary>Gets a value indicating whether another session changed the settings since they were loaded.</summary>
    public bool HasRemoteChange { get; private set; }

    /// <summary>Gets a value indicating whether the member list was refused (the add control is disabled).</summary>
    public bool MembersUnavailable { get; private set; }

    /// <summary>Gets the search of the "add a member" box.</summary>
    public MemberSearch Search { get; }

    /// <summary>Gets or sets the assignment mode.</summary>
    public RoutingMode Mode { get; set; } = RoutingMode.Manual;

    /// <summary>Gets or sets who may see the conversations; every mode uses it.</summary>
    public VisibilityMode Visibility { get; set; } = VisibilityMode.All;

    /// <summary>Gets a value indicating whether the mode shares new conversations among the people on the list.</summary>
    public bool AssignsAutomatically => this.Mode is RoutingMode.RoundRobin or RoutingMode.LoadBalanced;

    /// <summary>Gets a value indicating whether the mode takes turns, so weights, order and the cycle matter.</summary>
    public bool TakesTurns => this.Mode == RoutingMode.RoundRobin;

    /// <summary>Gets a value indicating whether the first person to reply takes the conversation in this mode.</summary>
    public bool OffersFirstReplier => this.Mode == RoutingMode.SelfClaim;

    /// <summary>Gets or sets the online policy.</summary>
    public OnlinePolicy OnlinePolicy { get; set; } = OnlinePolicy.IgnoreOnline;

    /// <summary>Gets or sets a value indicating whether the pool is shuffled each cycle.</summary>
    public bool ShuffleEachCycle { get; set; }

    /// <summary>Gets or sets a value indicating whether the first replier is auto-assigned.</summary>
    public bool AutoAssignFirstReplier { get; set; }

    /// <summary>Gets or sets a value indicating whether a returning customer keeps their agent.</summary>
    public bool KeepReturningCustomerAgent { get; set; }

    /// <summary>Gets or sets the maximum unreplied conversations per agent (0 = unlimited).</summary>
    public int MaxUnrepliedPerAgent { get; set; }

    /// <summary>Gets or sets a value indicating whether new weights apply to the running cycle now.</summary>
    public bool ApplyNewWeightsNow { get; set; }

    /// <summary>Gets the editable pool, in order.</summary>
    public IList<RoutingAgentRow> Agents => _agents;

    /// <summary>Gets a value indicating whether saving now would change anything on the server.</summary>
    public bool IsChanged
    {
        get
        {
            if (this.Loaded is not { } loaded)
            {
                return false;
            }

            RoutingSettingsSnapshot edited = this.Edited(loaded);
            return edited.Mode != loaded.Mode
                || edited.Visibility != loaded.Visibility
                || edited.OnlinePolicy != loaded.OnlinePolicy
                || edited.ShuffleEachCycle != loaded.ShuffleEachCycle
                || edited.AutoAssignFirstReplier != loaded.AutoAssignFirstReplier
                || edited.KeepReturningCustomerAgent != loaded.KeepReturningCustomerAgent
                || edited.MaxUnrepliedPerAgent != loaded.MaxUnrepliedPerAgent
                || this.AppliesWeightsNow
                || !edited.Agents.OrderBy(static a => a.SortOrder).Select(static a => (a.MemberId, a.Weight))
                    .SequenceEqual(loaded.Agents.OrderBy(static a => a.SortOrder).Select(static a => (a.MemberId, a.Weight)));
        }
    }

    /// <summary>Gets what saving would change, as keys of the words that name each part, in the order of the page.</summary>
    public IReadOnlyList<string> ChangedParts
    {
        get
        {
            if (this.Loaded is not { } loaded || !this.IsChanged)
            {
                return [];
            }

            RoutingSettingsSnapshot edited = this.Edited(loaded);
            List<string> parts = [];
            if (!edited.Agents.OrderBy(static a => a.SortOrder).Select(static a => (a.MemberId, a.Weight))
                    .SequenceEqual(loaded.Agents.OrderBy(static a => a.SortOrder).Select(static a => (a.MemberId, a.Weight))))
            {
                parts.Add("Routing_Part_People");
            }

            if (edited.Mode != loaded.Mode)
            {
                parts.Add("Routing_Part_Mode");
            }

            if (edited.Visibility != loaded.Visibility)
            {
                parts.Add("Routing_Part_Visibility");
            }

            if (edited.OnlinePolicy != loaded.OnlinePolicy
                || edited.ShuffleEachCycle != loaded.ShuffleEachCycle
                || edited.AutoAssignFirstReplier != loaded.AutoAssignFirstReplier
                || edited.KeepReturningCustomerAgent != loaded.KeepReturningCustomerAgent
                || edited.MaxUnrepliedPerAgent != loaded.MaxUnrepliedPerAgent
                || this.AppliesWeightsNow)
            {
                parts.Add("Routing_Part_Rules");
            }

            return parts;
        }
    }

    /// <summary>Puts back what was read from the server.</summary>
    public void Discard()
    {
        if (this.Loaded is not { } loaded || this.IsBusy)
        {
            return;
        }

        bool remote = this.HasRemoteChange;
        this.Adopt(loaded);
        this.HasRemoteChange = remote;
        this.ErrorKey = null;
        this.RaiseChanged();
    }

    private bool AppliesWeightsNow => this.ApplyNewWeightsNow && this.TakesTurns;

    /// <summary>Gets a value indicating whether a cycle-based mode has an empty pool.</summary>
    public bool ShowEmptyPoolWarning => this.Loaded is not null && _agents.Count == 0 && this.AssignsAutomatically;

    /// <summary>Gets a value indicating whether the server refused to say who can receive.</summary>
    public bool AvailabilityForbidden { get; private set; }

    /// <summary>Gets a value indicating whether reading who can receive failed.</summary>
    public bool AvailabilityFailed { get; private set; }

    /// <summary>Gets a value indicating whether no saved pool member can be given a new customer now.</summary>
    public bool PoolCannotReceive
        => this.Loaded is { Agents.Count: > 0 } loaded
            && loaded.Agents.All(a => this.BlockerOf(a.MemberId) is not (null or AgentBlocker.None));

    /// <summary>Returns why this member cannot be given a new customer now by the saved settings, or null when unknown.</summary>
    public AgentBlocker? BlockerOf(Guid memberId)
    {
        if (this.Loaded is not { } loaded || !_availability.TryGetValue(memberId, out AgentAvailabilitySnapshot? agent))
        {
            return null;
        }

        return AgentReadiness.Of(agent, _directory?.IsInactive(memberId) != true, [loaded]);
    }

    /// <summary>Reads who can receive customers; one request, and none while offline or while one is in flight.</summary>
    public async Task LoadAvailabilityAsync(CancellationToken ct = default)
    {
        IRoutingSocketClient? omni = _client();
        if (omni is null || _offline || _pushed is not null)
        {
            return;
        }

        Dictionary<Guid, AgentAvailabilitySnapshot> pushed = [];
        _pushed = pushed;
        IReadOnlyList<AgentAvailabilitySnapshot> agents = [];
        OpStatus status;
        try
        {
            ListAgentAvailabilityOutcome outcome = await omni.ListAgentAvailabilityAsync(ct).ConfigureAwait(false);
            status = outcome.Status;
            agents = outcome.Agents;
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            status = ScreenErrors.IsForbidden(ex) ? OpStatus.Forbidden : OpStatus.Fault;
        }
        finally
        {
            _pushed = null;
        }

        // Old marks are never left standing as current: a failed read removes them.
        _availability.Clear();
        if (status == OpStatus.Ok && !_offline)
        {
            foreach (AgentAvailabilitySnapshot agent in agents.Concat(pushed.Values))
            {
                _availability[agent.MemberId] = agent;
            }
        }

        this.AvailabilityForbidden = status == OpStatus.Forbidden;
        this.AvailabilityFailed = status is not (OpStatus.Ok or OpStatus.Forbidden);
        this.RaiseChanged();
    }

    /// <summary>Records that the connection was lost or is back; the marks go until they are read again.</summary>
    public void SetOffline(bool offline)
    {
        if (offline == _offline)
        {
            return;
        }

        _offline = offline;
        if (offline)
        {
            _availability.Clear();
            this.RaiseChanged();
            return;
        }

        this.RaiseChanged();
        _ = this.LoadAvailabilityAsync();
    }

    /// <summary>Returns the display name of a pool member, or null when the member is not in the organization list.</summary>
    public string? DisplayNameOf(Guid memberId) => _directory?.NameOf(memberId) ?? _known.GetValueOrDefault(memberId);

    /// <summary>Returns whether the member list proves that a member without a name is no longer active.</summary>
    public bool IsGone(Guid memberId) => this.DisplayNameOf(memberId) is null && _directory?.IsInactive(memberId) == true;

    /// <summary>Gets a value indicating whether the list that was read leaves some pool members without a name.</summary>
    public bool SomeNamesMissing => _directory is not null && _agents.Any(a => this.DisplayNameOf(a.MemberId) is null && !this.IsGone(a.MemberId));

    /// <summary>Loads the settings and the member list and (re)subscribes to change hints.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        IRoutingSocketClient? omni = _client();
        if (omni is null)
        {
            return;
        }

        this.Attach(omni);
        _refresh ??= new PeriodicRefresh(_time, this.RefreshAsync);
        this.IsLoading = this.Loaded is null;
        this.ErrorKey = null;
        this.RaiseChanged();
        try
        {
            GetRoutingSettingsOutcome outcome = await omni.GetRoutingSettingsAsync(_channelAccountId, ct).ConfigureAwait(false);
            if (outcome.IsOk)
            {
                this.Adopt(outcome.Settings);
            }
            else
            {
                this.ErrorKey = outcome.Status == OpStatus.NotFound ? "Routing_Error_AccountGone" : ScreenErrors.ForStatus(outcome.Status);
                this.CanRetryLoad = outcome.Status is not (OpStatus.NotFound or OpStatus.Forbidden);
            }

            await this.LoadMembersAsync(ct).ConfigureAwait(false);
            await this.LoadAvailabilityAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            this.ErrorKey = ScreenErrors.ForException(ex);
            this.CanRetryLoad = !ScreenErrors.IsForbidden(ex);
        }
        finally
        {
            this.IsLoading = false;
        }

        this.RaiseChanged();
    }

    /// <summary>Re-attaches the change subscription after the connection was replaced.</summary>
    public void Sync()
    {
        IRoutingSocketClient? omni = _client();
        if (omni is not null && !ReferenceEquals(omni, _attached))
        {
            this.Attach(omni);
            this.HasRemoteChange = true;
            this.RaiseChanged();
            _ = this.LoadAvailabilityAsync();
        }
    }

    /// <summary>Adds <paramref name="memberId"/> to the pool; returns false for a duplicate or a full pool.</summary>
    public bool AddAgent(Guid memberId)
    {
        if (_agents.Count >= MaxAgents || _agents.Any(a => a.MemberId == memberId))
        {
            return false;
        }

        // The pool keeps the name of the person picked, whatever the search shows next.
        if (this.Search.Results.FirstOrDefault(m => m.MemberId == memberId) is { } picked)
        {
            _known[memberId] = picked.DisplayName;
        }

        _agents.Add(new RoutingAgentRow(memberId, 1));
        this.RaiseChanged();
        return true;
    }

    /// <summary>Removes the pool row at <paramref name="index"/>.</summary>
    public void RemoveAgent(int index)
    {
        if (index >= 0 && index < _agents.Count)
        {
            _agents.RemoveAt(index);
            this.RaiseChanged();
        }
    }

    /// <summary>Moves a pool row one position up.</summary>
    public void MoveUp(int index) => this.Swap(index, index - 1);

    /// <summary>Moves a pool row one position down.</summary>
    public void MoveDown(int index) => this.Swap(index, index + 1);

    /// <summary>Validates and saves; returns true when the server accepted the change.</summary>
    public async Task<bool> SaveAsync(CancellationToken ct = default)
    {
        IRoutingSocketClient? omni = _client();
        RoutingSettingsSnapshot? loaded = this.Loaded;
        if (omni is null || loaded is null || this.IsBusy)
        {
            return false;
        }

        RoutingSettingsSnapshot edited = this.Edited(loaded);
        (string? invalid, FormField faulty) = Validate(edited);
        if (invalid is not null)
        {
            this.ErrorKey = invalid;
            this.FieldInError = faulty;
            this.RaiseChanged();
            return false;
        }

        bool ok = await _command.RunAsync(
            () => omni.SetRoutingSettingsAsync(edited, this.AppliesWeightsNow, ct),
            k => this.ErrorKey = k,
            ct,
            static status => status == OpStatus.Invalid ? "Routing_Error_Invalid" : CommandError(status),
            this.RaiseChanged).ConfigureAwait(false);
        if (ok)
        {
            _savedAt = _time.GetUtcNow();
            this.Adopt(edited);
            await this.LoadAvailabilityAsync(ct).ConfigureAwait(false);
        }

        this.RaiseChanged();
        return ok;
    }

    /// <summary>Restarts the round-robin cycle; returns true when the server accepted it.</summary>
    public async Task<bool> ResetCycleAsync(CancellationToken ct = default)
    {
        IRoutingSocketClient? omni = _client();
        if (omni is null || this.IsBusy)
        {
            return false;
        }

        bool ok = await _command.RunAsync(
            () => omni.ResetRoutingCycleAsync(_channelAccountId, ct),
            k => this.ErrorKey = k,
            ct,
            CommandError,
            this.RaiseChanged).ConfigureAwait(false);
        this.RaiseChanged();
        return ok;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _refresh?.Dispose();
        _refresh = null;
        _subscription?.Dispose();
        _subscription = null;
        _availabilitySubscription?.Dispose();
        _availabilitySubscription = null;
        _attached = null;
        this.Search.Dispose();
    }

    private Task RefreshAsync()
        => this.Loaded is null || this.IsLoading || this.AvailabilityForbidden ? Task.CompletedTask : this.LoadAvailabilityAsync();

    private static string CommandError(OpStatus status)
        => status == OpStatus.NotFound ? "Routing_Error_AccountGone" : ScreenErrors.ForStatus(status);

    // What saving would send: what the chosen mode shows, and the loaded value of everything it does not.
    private RoutingSettingsSnapshot Edited(RoutingSettingsSnapshot loaded)
    {
        bool shares = this.AssignsAutomatically;
        return loaded with
        {
            Mode = this.Mode,
            Visibility = this.Visibility,
            OnlinePolicy = shares ? this.OnlinePolicy : loaded.OnlinePolicy,
            ShuffleEachCycle = this.TakesTurns ? this.ShuffleEachCycle : loaded.ShuffleEachCycle,
            AutoAssignFirstReplier = this.OffersFirstReplier ? this.AutoAssignFirstReplier : loaded.AutoAssignFirstReplier,
            KeepReturningCustomerAgent = shares ? this.KeepReturningCustomerAgent : loaded.KeepReturningCustomerAgent,
            MaxUnrepliedPerAgent = shares ? this.MaxUnrepliedPerAgent : loaded.MaxUnrepliedPerAgent,
            Agents = shares ? this.EditedAgents(loaded) : loaded.Agents,
        };
    }

    // Weights and order belong to taking turns. In the other sharing mode only who is on the list is shown: those who
    // were there keep their weight and place, newcomers follow with the weight of a new row.
    private RoutingAgentSnapshot[] EditedAgents(RoutingSettingsSnapshot loaded)
    {
        if (this.TakesTurns)
        {
            return [.. _agents.Select(static (a, i) => new RoutingAgentSnapshot(a.MemberId, a.Weight, i))];
        }

        Dictionary<Guid, RoutingAgentSnapshot> stored = loaded.Agents.ToDictionary(static a => a.MemberId);
        return
        [
            .. _agents
                .OrderBy(a => stored.TryGetValue(a.MemberId, out RoutingAgentSnapshot? old) ? old.SortOrder : int.MaxValue)
                .Select((a, i) => new RoutingAgentSnapshot(a.MemberId, stored.TryGetValue(a.MemberId, out RoutingAgentSnapshot? old) ? old.Weight : 1, i)),
        ];
    }

    private static (string? Key, FormField Field) Validate(RoutingSettingsSnapshot edited)
    {
        if (edited.MaxUnrepliedPerAgent is < 0 or > MaxUnrepliedLimit)
        {
            return ("Routing_Error_MaxUnreplied", FormField.MaxUnreplied);
        }

        if (edited.Agents.Count > MaxAgents)
        {
            return ("Routing_Error_TooManyAgents", FormField.None);
        }

        if (edited.Agents.Any(static a => a.Weight is < 1 or > MaxWeight))
        {
            return ("Routing_Error_Weight", FormField.Weight);
        }

        return (edited.Agents.Select(static a => a.MemberId).Distinct().Count() != edited.Agents.Count ? "Routing_Error_Duplicate" : null, FormField.None);
    }

    private void Swap(int a, int b)
    {
        if (a < 0 || b < 0 || a >= _agents.Count || b >= _agents.Count)
        {
            return;
        }

        (_agents[a], _agents[b]) = (_agents[b], _agents[a]);
        this.RaiseChanged();
    }

    private void Adopt(RoutingSettingsSnapshot settings)
    {
        this.Loaded = settings;
        this.Mode = settings.Mode;
        this.Visibility = settings.Visibility;
        this.OnlinePolicy = settings.OnlinePolicy;
        this.ShuffleEachCycle = settings.ShuffleEachCycle;
        this.AutoAssignFirstReplier = settings.AutoAssignFirstReplier;
        this.KeepReturningCustomerAgent = settings.KeepReturningCustomerAgent;
        this.MaxUnrepliedPerAgent = settings.MaxUnrepliedPerAgent;
        this.ApplyNewWeightsNow = false;
        _agents.Clear();
        _agents.AddRange(settings.Agents.OrderBy(static a => a.SortOrder).Select(static a => new RoutingAgentRow(a.MemberId, a.Weight)));
        this.HasRemoteChange = false;
    }

    private async Task LoadMembersAsync(CancellationToken ct)
    {
        IMemberSocketClient? identity = _identity();
        if (identity is null)
        {
            this.MembersUnavailable = true;
            return;
        }

        MemberReading? reading = null;
        OpStatus status;
        try
        {
            reading = await MemberReading.ReadAsync(identity, _can, ct).ConfigureAwait(false);
            status = reading.Status;
            if (status == OpStatus.Ok)
            {
                await reading.NameMissingAsync(identity, _agents.Select(static a => a.MemberId), _known, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ScreenErrors.IsForbidden(ex))
        {
            status = OpStatus.Forbidden;
        }

        if (status is not (OpStatus.Ok or OpStatus.Forbidden))
        {
            this.ErrorKey ??= ScreenErrors.ForStatus(status);
        }

        _directory = status == OpStatus.Ok ? reading : null;
        this.MembersUnavailable = _directory is null;
    }

    private void Attach(IRoutingSocketClient omni)
    {
        if (ReferenceEquals(omni, _attached))
        {
            return;
        }

        _subscription?.Dispose();
        _attached = omni;
        _subscription = omni.SubscribeRoutingSettingsChanged(this.OnRemoteChange);
        _availabilitySubscription?.Dispose();
        _availabilitySubscription = omni.SubscribeAgentAvailabilityChanged(this.OnAvailabilityChanged);
    }

    private void OnAvailabilityChanged(AgentAvailabilitySnapshot agent)
    {
        _availability[agent.MemberId] = agent;
        _pushed?[agent.MemberId] = agent;

        this.RaiseChanged();
    }

    private void OnRemoteChange(Guid channelAccountId)
    {
        if (channelAccountId != _channelAccountId)
        {
            return;
        }

        if (_time.GetUtcNow() - _savedAt <= s_selfEcho)
        {
            return;
        }

        this.HasRemoteChange = true;
        this.RaiseChanged();
    }

    private void RaiseChanged() => this.Changed?.Invoke();
}
