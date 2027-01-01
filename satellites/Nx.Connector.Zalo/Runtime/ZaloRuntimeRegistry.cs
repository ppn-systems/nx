// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Connector.Zalo.Internal;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Zalo.Net.Contracts;
using Nx.Satellites.Runtime;

namespace Nx.Connector.Zalo.Runtime;

/// <summary>Lets the sender find the live session of an account managed by this process.</summary>
internal interface IZaloSessionProvider
{
    ZaloSession? GetSession(Guid channelAccountId);
}

/// <summary>Starts, stops, and restarts account runtimes for the command processor.</summary>
internal interface IZaloRuntimeController
{
    /// <summary>Starts (or restarts) the runtime; returns false when another replica owns the Zalo uid lease.</summary>
    /// <remarks>For a person's request: it starts at once, whatever delay an earlier fault left.</remarks>
    Task<bool> StartAsync(OrganizationId organizationId, Guid channelAccountId, bool backfill, CancellationToken ct);

    Task StopAsync(Guid channelAccountId, CancellationToken ct);

    /// <summary>Whether a stopped listener of the account has not ended yet, so that no new one may start.</summary>
    bool IsAwaitingListenerEnd(Guid channelAccountId);
}

/// <summary>Owns the account runtimes of this process and the Zalo-uid leases behind them.</summary>
internal sealed class ZaloRuntimeRegistry : IZaloSessionProvider, IZaloRuntimeController, IDisposable
{
    private readonly ZaloRuntimeServices _services;
    private readonly IZaloUidLeases _leases;
    private readonly int _maxAccounts;
    private readonly ConcurrentDictionary<Guid, Entry> _entries = new();
    private readonly SemaphoreSlim _gate = new(1, 1);

    // Accounts (with their Zalo uid) whose stopped listener still runs: the lease stays held and no start is made.
    private readonly ConcurrentDictionary<Guid, string> _draining = new();

    // Outlives the runtime objects. The map is used under the gate; a state has one writer, its account's runtime.
    private readonly Dictionary<Guid, ZaloRestartState> _restarts = [];

    public ZaloRuntimeRegistry(ZaloRuntimeServices services, IZaloUidLeases leases, int maxAccounts)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(leases);
        _services = services;
        _leases = leases;
        _maxAccounts = maxAccounts;
        _leases.Lost += this.OnLeasesLost;
    }

    /// <summary>Raised when an account's <see cref="CanSend"/> turns true, so its pending jobs need not wait for a sweep.</summary>
    public event Action<OrganizationId, Guid>? BecameSendable;

    /// <summary>Accounts with a running runtime in this process, for outbound sweeps. A runtime that ended is removed.</summary>
    public IReadOnlyList<(OrganizationId OrganizationId, Guid ChannelAccountId)> ManagedAccounts
        => [.. _entries.Values.Select(static e => (e.Runtime.OrganizationId, e.Runtime.ChannelAccountId))];

    public void Dispose()
    {
        _leases.Lost -= this.OnLeasesLost;
        _gate.Dispose();
    }

    public bool IsManaged(Guid channelAccountId) => _entries.ContainsKey(channelAccountId);

    /// <summary>The assignment the account's runtime connected with; <see langword="null"/> without a runtime or before it read it.</summary>
    public EgressProxyBinding? AppliedProxy(Guid channelAccountId)
        => _entries.TryGetValue(channelAccountId, out Entry? entry) ? entry.Runtime.AppliedProxy : null;

    /// <summary>Stops new sends of an account whose runtime is about to be replaced.</summary>
    public void Retire(Guid channelAccountId)
    {
        if (_entries.TryGetValue(channelAccountId, out Entry? entry))
        {
            entry.Runtime.Retire();
        }
    }

    /// <summary>
    /// Replaces the runtime of an account whose proxy assignment changed. It is not a fault: no delay, no state write and
    /// no lost job, and the old listener has ended before a new one starts, as for every restart.
    /// </summary>
    public async Task RestartForProxyAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!_entries.TryRemove(channelAccountId, out Entry? entry))
            {
                return;
            }

            await this.StopCoreAsync(entry, ct).ConfigureAwait(false);
            ZaloRestartState restart = this.RestartStateFor(channelAccountId);
            restart.Proxy = null;
            _ = await this.StartCoreAsync(organizationId, channelAccountId, true, restart, ct).ConfigureAwait(false);
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    /// <summary>The account's proxy gave a send no way to Zalo: see <see cref="ZaloAccountRuntime.RefuseProxy"/>.</summary>
    public void RefuseProxy(Guid channelAccountId)
    {
        if (_entries.TryGetValue(channelAccountId, out Entry? entry))
        {
            entry.Runtime.RefuseProxy();
        }
    }

    /// <summary>Whether the account's outbound jobs may be claimed now; see <see cref="ZaloAccountRuntime.CanSend"/>.</summary>
    public bool CanSend(Guid channelAccountId)
        => _entries.TryGetValue(channelAccountId, out Entry? entry) && entry.Runtime.CanSend;

    public bool IsAwaitingListenerEnd(Guid channelAccountId) => _draining.ContainsKey(channelAccountId);

    public ZaloSession? GetSession(Guid channelAccountId)
        => _entries.TryGetValue(channelAccountId, out Entry? entry) ? entry.Runtime.Session : null;

    public async Task<bool> StartAsync(OrganizationId organizationId, Guid channelAccountId, bool backfill, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_entries.TryGetValue(channelAccountId, out Entry? existing))
            {
                await this.StopCoreAsync(existing, ct).ConfigureAwait(false);
                _ = _entries.TryRemove(channelAccountId, out _);
            }

            ZaloRestartState restart = this.RestartStateFor(channelAccountId);
            restart.AllowNow();
            return await this.StartCoreAsync(organizationId, channelAccountId, backfill, restart, ct).ConfigureAwait(false);
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    /// <summary>
    /// The supervisor's restart of an unmanaged account: it waits out the delay of the last fault, and stores a
    /// terminal status that is still pending instead of logging in again.
    /// </summary>
    public async Task<bool> ResumeAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct, EgressProxyBinding? proxy = null)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_entries.ContainsKey(channelAccountId))
            {
                return false;
            }

            ZaloRestartState restart = this.RestartStateFor(channelAccountId);
            if (restart.TerminalReason is { } reason)
            {
                await _services.Accounts
                    .SetChannelAccountStateAsync(organizationId, channelAccountId, ChannelAccountState.NeedsRelogin, reason, ct)
                    .ConfigureAwait(false);
                _services.Logger.AccountStateChanged(channelAccountId, ChannelAccountState.NeedsRelogin, reason);
                restart.TerminalReason = null;
                return false;
            }

            if (proxy is { } current)
            {
                restart.ClearDelayOnProxyChange(current);
            }

            return _services.Time.GetUtcNow() >= restart.NotBefore
                && await this.StartCoreAsync(organizationId, channelAccountId, false, restart, ct).ConfigureAwait(false);
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    // The caller holds the gate and there is no entry for the account.
    private async Task<bool> StartCoreAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        bool backfill,
        ZaloRestartState restart,
        CancellationToken ct)
    {
        if (_entries.Count >= _maxAccounts)
        {
            return false;
        }

        ChannelAccountRecord? account = await _services.Accounts
            .GetChannelAccountAsync(organizationId, channelAccountId, ct)
            .ConfigureAwait(false);
        if (account is not { ExternalAccountUid: { Length: > 0 } uid } || account.State == ChannelAccountState.Disabled)
        {
            return false;
        }

        if (_draining.ContainsKey(channelAccountId) || _draining.Values.Contains(uid, StringComparer.Ordinal))
        {
            // Two listeners of one Zalo account kick each other out. The sweep tries again; until then it is not shown as active.
            if (account.State == ChannelAccountState.Active)
            {
                await _services.Accounts
                    .SetChannelAccountStateAsync(organizationId, channelAccountId, ChannelAccountState.Degraded, "reconnecting", ct)
                    .ConfigureAwait(false);
                _services.Logger.AccountStateChanged(channelAccountId, ChannelAccountState.Degraded, "reconnecting");
            }

            return false;
        }

        if (!await _leases.TryAcquireAsync(uid, ct).ConfigureAwait(false))
        {
            _services.Logger.LeaseUnavailable(channelAccountId);
            return false;
        }

        // Ownership moves to the registry entry; StopCoreAsync disposes it.
#pragma warning disable CA2000
        ZaloAccountRuntime runtime = new(_services, organizationId, channelAccountId, backfill, restart, this.OnBecameSendable);
        Entry entry = new(runtime, uid);
        _entries[channelAccountId] = entry;
        runtime.Start();
#pragma warning restore CA2000
        _ = this.ObserveCompletionAsync(entry);
        return true;
    }

    private void OnBecameSendable(OrganizationId organizationId, Guid channelAccountId)
        => this.BecameSendable?.Invoke(organizationId, channelAccountId);

    private ZaloRestartState RestartStateFor(Guid channelAccountId)
    {
        if (!_restarts.TryGetValue(channelAccountId, out ZaloRestartState? restart))
        {
            restart = new ZaloRestartState();
            _restarts[channelAccountId] = restart;
        }

        return restart;
    }

    public async Task StopAsync(Guid channelAccountId, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_entries.TryRemove(channelAccountId, out Entry? entry))
            {
                await this.StopCoreAsync(entry, ct).ConfigureAwait(false);
            }

            _ = _restarts.Remove(channelAccountId);
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    /// <summary>Stops every runtime within <paramref name="budget"/> and releases all leases.</summary>
    public async Task StopAllAsync(TimeSpan budget)
    {
        using CancellationTokenSource timeout = new(budget, _services.Time);
        await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            foreach (Entry entry in _entries.Values.ToArray())
            {
                Task stop = this.StopCoreAsync(entry, CancellationToken.None);
                Task winner = await Task.WhenAny(stop, Task.Delay(Timeout.InfiniteTimeSpan, timeout.Token)).ConfigureAwait(false);
                if (winner != stop)
                {
                    _services.Logger.ShutdownTimeout(entry.Runtime.ChannelAccountId);
                }
            }

            _entries.Clear();
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    // A runtime that ends itself (terminal state or fault) is removed and its uid lease released, so
    // another replica can take the account. The reference check makes this a no-op when the entry was already
    // replaced or removed by Start, Stop, StopAll or a lost lease connection.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Detached observer: a failure that is not logged here is lost, because a stop no longer rethrows it.")]
    private async Task ObserveCompletionAsync(Entry entry)
    {
        try
        {
            await entry.Runtime.Completion.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Stopped.
        }
        catch (Exception ex)
        {
            // The runtime reports what it expects itself, so whatever arrives here has not been logged yet.
            _services.Logger.RuntimeEndFailed(entry.Runtime.ChannelAccountId, ErrorDescription.Of(ex));
        }

        try
        {
            await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        try
        {
            Guid id = entry.Runtime.ChannelAccountId;
            if (_entries.TryGetValue(id, out Entry? current) && ReferenceEquals(current, entry))
            {
                _ = _entries.TryRemove(id, out _);
                await this.StopCoreAsync(entry, CancellationToken.None).ConfigureAwait(false);
                _services.Logger.RuntimeRemoved(id);
            }
        }
        finally
        {
            this.ReleaseGateIfAlive();
        }
    }

    // The detached completion/lease-lost tasks can outlive Dispose, which disposes the gate; releasing it then is a no-op.
    private void ReleaseGateIfAlive()
    {
        try
        {
            _ = _gate.Release();
        }
        catch (ObjectDisposedException)
        {
            // The registry was disposed while this detached task was running.
        }
    }

    private async Task StopCoreAsync(Entry entry, CancellationToken ct)
    {
        await entry.Runtime.DisposeAsync().ConfigureAwait(false);
        if (entry.Runtime.AppliedProxy is { } applied)
        {
            this.RestartStateFor(entry.Runtime.ChannelAccountId).Proxy = applied;
        }

        if (!this.HoldWhileListening(entry))
        {
            await this.ReleaseLeaseAsync(entry.Uid, ct).ConfigureAwait(false);
        }
    }

    // True when the stopped listener still runs: the lease is then released only once it has ended. The caller holds the gate.
    private bool HoldWhileListening(Entry entry)
    {
        Task listener = entry.Runtime.ListenerEnded;
        if (listener.IsCompleted)
        {
            return false;
        }

        Guid id = entry.Runtime.ChannelAccountId;
        _draining[id] = entry.Uid;
        _ = this.ReleaseWhenEndedAsync(id, entry.Uid, listener);
        return true;
    }

    private async Task ReleaseWhenEndedAsync(Guid channelAccountId, string uid, Task listener)
    {
        // How it ended does not matter, only that it did.
        await listener.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        try
        {
            await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            // The process is stopping: the lock ends with its connection.
            return;
        }

        try
        {
            await this.ReleaseLeaseAsync(uid, CancellationToken.None).ConfigureAwait(false);
            _ = _draining.TryRemove(channelAccountId, out _);
        }
        finally
        {
            this.ReleaseGateIfAlive();
        }
    }

    private async Task ReleaseLeaseAsync(string uid, CancellationToken ct)
    {
        try
        {
            await _leases.ReleaseAsync(uid, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Normally the lease connection is gone and PostgreSQL already released the lock.
            _services.Logger.LeaseReleaseFailed(ErrorDescription.Of(ex));
        }
    }

    private void OnLeasesLost()
    {
        int count = _entries.Count;
        _services.Logger.LeaseLost(count);

        // A supervisor sweep restarts the accounts once the lease connection is back and their delay has passed.
        _ = Task.Run(async () =>
        {
            try
            {
                await _gate.WaitAsync().ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            try
            {
                Entry[] lost = [.. _entries.Values];

                // Every lease is gone and another replica may connect any of these uids: each listener is cancelled
                // before anything is awaited, and no database write comes in between.
                await Task.WhenAll(lost.Select(static e => e.Runtime.StopAsync())).ConfigureAwait(false);
                foreach (Entry entry in lost)
                {
                    await entry.Runtime.InterruptAsync().ConfigureAwait(false);
                    await entry.Runtime.DisposeAsync().ConfigureAwait(false);

                    // The locks are gone, but a listener that still runs must not get a second one beside it here.
                    _ = this.HoldWhileListening(entry);
                }

                _entries.Clear();
            }
            finally
            {
                this.ReleaseGateIfAlive();
            }
        });
    }

    private sealed record Entry(ZaloAccountRuntime Runtime, string Uid);
}
