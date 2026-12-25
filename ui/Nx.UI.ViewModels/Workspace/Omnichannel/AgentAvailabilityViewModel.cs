// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Routing;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace.Omnichannel;

/// <summary>Why the last own-status change failed.</summary>
public enum AgentAvailabilityFailure
{
    /// <summary>No failure.</summary>
    None = 0,

    /// <summary>The server refused the change (for example a manager locked the agent).</summary>
    Forbidden = 1,

    /// <summary>Any other failure.</summary>
    Failed = 2,
}

/// <summary>
/// Receive status of the signed-in agent (Available/Away, optimistic with revert) and, for holders of
/// <c>omnichannel.conversation.assign</c>, the live team list. The server stays the authority; hiding the team only
/// avoids showing data the role does not need.
/// </summary>
public sealed partial class AgentAvailabilityViewModel : ObservableObject, IDisposable
{
    private readonly IWorkspaceSession _session;
    private readonly IUIDispatcher _dispatcher;
    private readonly Dictionary<Guid, AgentAvailabilityItem> _items = [];
    private readonly Dictionary<Guid, string> _names = [];
    private readonly HashSet<Guid> _unresolved = [];
    private IDisposable? _subscription;
    private bool _listening;
    private bool _started;
    private bool _disposed;
    private bool _unknownRefreshPending;
    private bool _lastCanViewTeam;
    private int _generation;

    /// <summary>Creates the view model over the session.</summary>
    public AgentAvailabilityViewModel(IWorkspaceSession session, IUIDispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(dispatcher);
        _session = session;
        _dispatcher = dispatcher;
    }

    /// <summary>Gets a value indicating whether the session offers availability at all.</summary>
    public bool IsSupported => _session.AgentAvailabilityClient is not null;

    /// <summary>Gets a value indicating whether the member may see and change the own status.</summary>
    public bool CanUse => this.IsSupported && this.Permissions.CanRead;

    /// <summary>Gets a value indicating whether the member may see the team list.</summary>
    public bool CanViewTeam => this.IsSupported && this.Permissions.CanAssign;

    /// <summary>Gets a value indicating whether the own status may be changed now.</summary>
    public bool CanChangeOwn => this.CanUse && !this.IsOwnLocked && !this.IsBusy;

    /// <summary>Gets a value indicating whether the own status is Available.</summary>
    public bool IsOwnAvailable => this.OwnAvailability == AgentAvailability.Available;

    /// <summary>Gets a value indicating whether the own status is Away.</summary>
    public bool IsOwnAway => this.OwnAvailability == AgentAvailability.Away;

    /// <summary>Gets a value indicating whether the own status is Locked by a manager.</summary>
    public bool IsOwnLocked => this.OwnAvailability == AgentAvailability.Locked;

    /// <summary>Gets the team rows ordered Available, Away, Locked; empty without the assign permission.</summary>
    public ObservableCollection<AgentAvailabilityRowViewModel> Team { get; } = [];

    /// <summary>Gets the number of Available agents in <see cref="Team"/>.</summary>
    public int AvailableCount { get; private set; }

    /// <summary>Gets the number of Away agents in <see cref="Team"/>.</summary>
    public int AwayCount { get; private set; }

    /// <summary>Gets the number of Locked agents in <see cref="Team"/>.</summary>
    public int LockedCount { get; private set; }

    /// <summary>Gets or sets the own receive status.</summary>
    [ObservableProperty]
    public partial AgentAvailability OwnAvailability { get; set; } = AgentAvailability.Available;

    /// <summary>Gets or sets a value indicating whether an own-status change is in flight.</summary>
    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    /// <summary>Gets or sets why the last own-status change failed.</summary>
    [ObservableProperty]
    public partial AgentAvailabilityFailure LastFailure { get; set; }

    /// <summary>Gets or sets a value indicating whether the details dialog is open.</summary>
    [ObservableProperty]
    public partial bool IsDialogOpen { get; set; }

    private OmnichannelPermissionSet Permissions => _session.OmnichannelPermissions ?? OmnichannelPermissionSet.Empty;

    private Guid SelfId => _session.Account?.MemberId ?? Guid.Empty;

    /// <summary>
    /// Starts once: listens for permission and reconnect changes, and, while the member may use the feature,
    /// subscribes to pushes and loads. A later grant starts it and a later revoke stops it.
    /// </summary>
    [RelayCommand]
    public async Task StartAsync()
    {
        if (_disposed || _listening || !this.IsSupported)
        {
            return;
        }

        _listening = true;
        _session.OmnichannelPermissionsChanged += this.OnPermissionsChanged;
        if (_session is ISessionConnectionWorkspaceSession connection)
        {
            connection.ConnectionStateChanged += this.OnConnectionStateChanged;
        }

        _lastCanViewTeam = this.CanViewTeam;
        if (this.CanUse)
        {
            await this.BeginAsync().ConfigureAwait(true);
        }
    }

    /// <summary>Reloads the own status and, for assign holders, the team. Only the latest call applies.</summary>
    [RelayCommand]
    public async Task RefreshAsync(CancellationToken ct = default)
    {
        IAgentAvailabilityClient? client = _session.AgentAvailabilityClient;
        if (_disposed || client is null || !this.CanUse)
        {
            return;
        }

        int generation = ++_generation;
        try
        {
            (OpStatus status, IReadOnlyList<AgentAvailabilityItem> agents) = await client.ListAsync(ct).ConfigureAwait(true);
            if (generation != _generation || _disposed || status != OpStatus.Ok)
            {
                return;
            }

            bool viewTeam = this.CanViewTeam;
            IReadOnlyDictionary<Guid, string> names = new Dictionary<Guid, string>();
            if (viewTeam)
            {
                names = await this.ResolveNamesAsync(agents, ct).ConfigureAwait(true);
                if (generation != _generation || _disposed)
                {
                    return;
                }
            }

            this.ApplySnapshot(agents, names, viewTeam);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Keep the previous state; the next push, reconnect or manual refresh retries.
        }
        finally
        {
            if (generation == _generation)
            {
                _unknownRefreshPending = false;
            }
        }
    }

    private Task BeginAsync()
    {
        IAgentAvailabilityClient? client = _session.AgentAvailabilityClient;
        if (_started || _disposed || client is null)
        {
            return Task.CompletedTask;
        }

        _started = true;
        _subscription = client.Subscribe(item => _dispatcher.Post(() => this.Apply(item)));
        return this.RefreshAsync();
    }

    private void End()
    {
        _started = false;
        _generation++;
        _subscription?.Dispose();
        _subscription = null;
        this.ClearTeam();
    }

    /// <summary>Opens the details dialog.</summary>
    [RelayCommand]
    public void OpenDialog() => this.IsDialogOpen = true;

    /// <summary>Closes the details dialog.</summary>
    [RelayCommand]
    public void CloseDialog() => this.IsDialogOpen = false;

    /// <summary>Sets the own status to Available.</summary>
    [RelayCommand(CanExecute = nameof(CanChangeOwn))]
    public Task SetAvailableAsync() => this.SetOwnAsync(AgentAvailability.Available);

    /// <summary>Sets the own status to Away.</summary>
    [RelayCommand(CanExecute = nameof(CanChangeOwn))]
    public Task SetAwayAsync() => this.SetOwnAsync(AgentAvailability.Away);

    /// <summary>Ends the subscription; any push already posted is ignored.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _subscription?.Dispose();
        _subscription = null;
        if (_listening)
        {
            _session.OmnichannelPermissionsChanged -= this.OnPermissionsChanged;
            if (_session is ISessionConnectionWorkspaceSession connection)
            {
                connection.ConnectionStateChanged -= this.OnConnectionStateChanged;
            }
        }
    }

    partial void OnOwnAvailabilityChanged(AgentAvailability value)
    {
        this.OnPropertyChanged(nameof(this.IsOwnAvailable));
        this.OnPropertyChanged(nameof(this.IsOwnAway));
        this.OnPropertyChanged(nameof(this.IsOwnLocked));
        this.NotifyChangeOwn();
    }

    partial void OnIsBusyChanged(bool value) => this.NotifyChangeOwn();

    private async Task SetOwnAsync(AgentAvailability target)
    {
        IAgentAvailabilityClient? client = _session.AgentAvailabilityClient;
        if (client is null || !this.CanChangeOwn || target == this.OwnAvailability)
        {
            return;
        }

        AgentAvailability previous = this.OwnAvailability;
        this.IsBusy = true;
        this.LastFailure = AgentAvailabilityFailure.None;
        this.OwnAvailability = target;
        bool refreshAfter = false;
        try
        {
            OpStatus status = await client.SetOwnAsync(target).ConfigureAwait(true);
            if (status != OpStatus.Ok)
            {
                this.OwnAvailability = previous;
                this.LastFailure = status == OpStatus.Forbidden ? AgentAvailabilityFailure.Forbidden : AgentAvailabilityFailure.Failed;
                refreshAfter = status == OpStatus.Forbidden;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            this.OwnAvailability = previous;
            this.LastFailure = AgentAvailabilityFailure.Failed;
        }
        finally
        {
            this.IsBusy = false;
        }

        if (refreshAfter)
        {
            await this.RefreshAsync().ConfigureAwait(true);
        }
    }

    // A name that cannot be had leaves the row without one; the agent stays listed.
    private async Task<IReadOnlyDictionary<Guid, string>> ResolveNamesAsync(IReadOnlyList<AgentAvailabilityItem> agents, CancellationToken ct)
    {
        List<Guid> ids = new(agents.Count);
        foreach (AgentAvailabilityItem agent in agents)
        {
            ids.Add(agent.MemberId);
        }

        try
        {
            return await _session.ResolveMemberNamesAsync(ids, ct).ConfigureAwait(true) ?? new Dictionary<Guid, string>();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new Dictionary<Guid, string>();
        }
    }

    private void ApplySnapshot(IReadOnlyList<AgentAvailabilityItem> agents, IReadOnlyDictionary<Guid, string> names, bool viewTeam)
    {
        Guid self = this.SelfId;
        _items.Clear();
        foreach (AgentAvailabilityItem item in agents)
        {
            _items[item.MemberId] = item;
            if (item.MemberId == self)
            {
                this.OwnAvailability = item.Availability;
            }
        }

        // Names had earlier stay when this answer lacks them.
        foreach (KeyValuePair<Guid, string> pair in names)
        {
            _names[pair.Key] = pair.Value;
        }

        if (!viewTeam)
        {
            this.ClearTeam();
            return;
        }

        _unresolved.Clear();
        foreach (Guid id in _items.Keys)
        {
            if (!_names.ContainsKey(id))
            {
                _ = _unresolved.Add(id);
            }
        }

        List<AgentAvailabilityRowViewModel> rows = new(_items.Count);
        foreach (AgentAvailabilityItem item in _items.Values)
        {
            rows.Add(this.ToRow(item));
        }

        rows.Sort(CompareRows);
        this.Team.Clear();
        foreach (AgentAvailabilityRowViewModel row in rows)
        {
            this.Team.Add(row);
        }

        this.RecountTeam();
    }

    private void Apply(AgentAvailabilityItem item)
    {
        if (_disposed)
        {
            return;
        }

        if (item.MemberId == this.SelfId)
        {
            this.OwnAvailability = item.Availability;
        }

        if (!this.CanViewTeam)
        {
            return;
        }

        _items[item.MemberId] = item;
        AgentAvailabilityRowViewModel row = this.ToRow(item);
        for (int i = 0; i < this.Team.Count; i++)
        {
            if (this.Team[i].MemberId == item.MemberId)
            {
                this.Team.RemoveAt(i);
                break;
            }
        }

        int index = 0;
        while (index < this.Team.Count && CompareRows(this.Team[index], row) <= 0)
        {
            index++;
        }

        this.Team.Insert(index, row);
        this.RecountTeam();

        if (!_names.ContainsKey(item.MemberId) && !_unknownRefreshPending && _unresolved.Add(item.MemberId))
        {
            _unknownRefreshPending = true;
            _ = this.RefreshAsync();
        }
    }

    private void OnPermissionsChanged(OmnichannelPermissionSet set)
        => _dispatcher.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            this.OnPropertyChanged(nameof(this.CanUse));
            this.OnPropertyChanged(nameof(this.CanViewTeam));
            this.NotifyChangeOwn();
            bool canViewTeam = this.CanViewTeam;
            bool teamChanged = canViewTeam != _lastCanViewTeam;
            _lastCanViewTeam = canViewTeam;
            if (!this.CanUse)
            {
                this.CloseDialog();
                if (_started)
                {
                    this.End();
                }
            }
            else if (!_started)
            {
                _ = this.BeginAsync();
            }
            else if (teamChanged && canViewTeam)
            {
                _ = this.RefreshAsync();
            }
            else if (teamChanged)
            {
                this.ClearTeam();
            }
        });

    private void OnConnectionStateChanged(WorkspaceConnectionState state)
    {
        if (state == WorkspaceConnectionState.Connected)
        {
            _dispatcher.Post(() =>
            {
                if (!_disposed)
                {
                    _ = this.RefreshAsync();
                }
            });
        }
    }

    private AgentAvailabilityRowViewModel ToRow(AgentAvailabilityItem item)
        => new(item.MemberId, _names.GetValueOrDefault(item.MemberId, string.Empty), item.Availability, item.IsOnline, item.Unreplied, item.MemberId == this.SelfId);

    private static int CompareRows(AgentAvailabilityRowViewModel a, AgentAvailabilityRowViewModel b)
    {
        int c = a.Availability.CompareTo(b.Availability);
        if (c != 0)
        {
            return c;
        }

        c = b.IsOnline.CompareTo(a.IsOnline);
        if (c != 0)
        {
            return c;
        }

        c = string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
        return c != 0 ? c : a.MemberId.CompareTo(b.MemberId);
    }

    private void ClearTeam()
    {
        _items.Clear();
        this.Team.Clear();
        this.RecountTeam();
    }

    private void RecountTeam()
    {
        int available = 0;
        int away = 0;
        int locked = 0;
        foreach (AgentAvailabilityRowViewModel row in this.Team)
        {
            if (row.IsAvailable)
            {
                available++;
            }
            else if (row.IsAway)
            {
                away++;
            }
            else if (row.IsLocked)
            {
                locked++;
            }
        }

        this.AvailableCount = available;
        this.AwayCount = away;
        this.LockedCount = locked;
        this.OnPropertyChanged(nameof(this.AvailableCount));
        this.OnPropertyChanged(nameof(this.AwayCount));
        this.OnPropertyChanged(nameof(this.LockedCount));
    }

    private void NotifyChangeOwn()
    {
        this.OnPropertyChanged(nameof(this.CanChangeOwn));
        this.SetAvailableCommand.NotifyCanExecuteChanged();
        this.SetAwayCommand.NotifyCanExecuteChanged();
    }
}
