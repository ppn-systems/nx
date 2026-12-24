// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Commands;
using Nx.Connector.Zalo.Internal;
using Nx.Connector.Zalo.Outbound;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Satellites.Runtime;
using Nx.Satellites.Runtime.Hosting;

namespace Nx.Connector.Zalo.Runtime;

/// <summary>
/// Long-running loop of the connector: one LISTEN connection (catch-up sweep on every (re)connect), a periodic
/// fallback sweep, and orderly shutdown. Everything it does is driven by PostgreSQL tables; it never talks to Nx.Host.
/// </summary>
internal sealed class ZaloConnectorSupervisor : IDisposable
{
    public const string CommandChannel = "nx_omni_command";
    public const string OutboundChannel = "nx_omni_outbound";
    public const string MarkerChannel = "nx_omni_marker";

    private readonly IChannelAccountStore _accounts;
    private readonly IChannelRegistryStore _channelRegistry;
    private readonly IPostgresNotificationListener _listener;
    private readonly ZaloRuntimeRegistry _registry;
    private readonly ZaloCommandProcessor _commands;
    private readonly ZaloOutboundSender _sender;
    private readonly IZaloLeaseManager _leases;
    private readonly IEgressProxyStore? _proxies;
    private readonly TimeSpan _sweepInterval;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _sweepGate = new(1, 1);
    private readonly AccountPassPump<OrganizationId> _dispatcher;
    private readonly AccountPassPump<OrganizationId>? _markerPump;

    // The token of the running sweeps, for sends started between two of them.
    private CancellationToken _sweepToken;
    private volatile bool _swept;

    public ZaloConnectorSupervisor(
        IChannelAccountStore accounts,
        IChannelRegistryStore channelRegistry,
        IPostgresNotificationListener listener,
        ZaloRuntimeRegistry registry,
        ZaloCommandProcessor commands,
        ZaloOutboundSender sender,
        IZaloLeaseManager leases,
        TimeSpan sweepInterval,
        TimeProvider time,
        ILogger logger,
        ZaloConversationMarkerFlusher? markers,
        ZaloConversationMarkerPuller? puller,
        IEgressProxyStore? proxies = null)
    {
        if ((markers is null) != (puller is null))
        {
            throw new ArgumentException("The marker flusher and the marker puller are both set (kill switch on) or both null (kill switch off).", nameof(puller));
        }

        _accounts = accounts;
        _channelRegistry = channelRegistry;
        _listener = listener;
        _registry = registry;
        _commands = commands;
        _sender = sender;
        _leases = leases;
        _proxies = proxies;
        _sweepInterval = sweepInterval;
        _time = time;
        _logger = logger;
        _dispatcher = new AccountPassPump<OrganizationId>(
            sender.ProcessAccountAsync,
            (accountId, ex) => logger.OutboundPumpFailed(accountId, ex.GetType().Name));

        // Null when the marker kill switch is off: the marker channel is then not even listened to.
        // Push first, so a just-delivered local intent is not re-read as provider-newer by the pull of the same pass.
        _markerPump = markers is null || puller is null
            ? null
            : new AccountPassPump<OrganizationId>(
                async (organizationId, accountId, ct) =>
                {
                    await markers.ProcessAccountAsync(organizationId, accountId, ct).ConfigureAwait(false);
                    await puller.ProcessAccountAsync(organizationId, accountId, ct).ConfigureAwait(false);
                },
                (accountId, ex) => logger.MarkerPassFailed(accountId, ex.GetType().Name));
        registry.BecameSendable += this.OnBecameSendable;
    }

    /// <summary>Observer for the notification listener's failures: logs the exception type name only.</summary>
    internal static Action<Exception> CreateListenerErrorObserver(ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        return ConnectorRunLoop.ListenerErrorObserver(logger.ListenerFailed);
    }

    internal AccountPassPump<OrganizationId> Dispatcher => _dispatcher;

    internal AccountPassPump<OrganizationId>? MarkerPump => _markerPump;

    public void Dispose()
    {
        _registry.BecameSendable -= this.OnBecameSendable;
        _sweepGate.Dispose();
    }

    /// <summary>Runs until <paramref name="ct"/> is cancelled, then lets running passes drain and stops every runtime (see <see cref="ShutdownTiming"/>).</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        ConnectorRunLoop runLoop = new(
            _listener,
            _markerPump is null ? [CommandChannel, OutboundChannel] : [CommandChannel, OutboundChannel, MarkerChannel],
            this.OnNotificationAsync,
            this.SweepAsync,
            _sweepInterval,
            _time,
            ex => _logger.SweepFailed(ErrorDescription.Of(ex)),
            this.WhenIdleAsync);
        try
        {
            await runLoop.RunAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            await _registry.StopAllAsync(ShutdownTiming.SessionCloseBudget).ConfigureAwait(false);
        }
    }

    private async Task WhenIdleAsync()
    {
        await _dispatcher.WhenIdleAsync().ConfigureAwait(false);
        if (_markerPump is not null)
        {
            await _markerPump.WhenIdleAsync().ConfigureAwait(false);
        }

        await _commands.WhenIdleAsync().ConfigureAwait(false);
    }

    /// <summary>One full pass: restore runtimes, process commands, deliver outbound jobs.</summary>
    public async Task SweepAsync(CancellationToken ct)
    {
        await _sweepGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _sweepToken = ct;
            _swept = true;
            await _leases.PingAsync(ct).ConfigureAwait(false);

            // First, so nothing later in the sweep delays it: only the accounts whose runtime this process owns.
            IReadOnlyList<(OrganizationId OrganizationId, Guid ChannelAccountId)> served = _registry.ManagedAccounts;
            await this.StampServedAsync(served, ct).ConfigureAwait(false);
            await this.RestoreRuntimesAsync(ct).ConfigureAwait(false);

            // The accounts just restored, all of them after a process start, do not wait one more interval.
            await this.StampServedAsync(_registry.ManagedAccounts.Except(served), ct).ConfigureAwait(false);

            foreach (OrganizationId organizationId in await _channelRegistry.ListOrganizationIdsAsync(ct).ConfigureAwait(false))
            {
                try
                {
                    await _commands.ProcessOrganizationAsync(organizationId, ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    _logger.SweepItemFailed("commands", ex.GetType().Name);
                }
            }

            // Sends run on per-account pumps: a sweep (including the catch-up on every reconnect) never waits for Zalo.
            foreach ((OrganizationId organizationId, Guid accountId) in _registry.ManagedAccounts)
            {
                if (_registry.CanSend(accountId))
                {
                    _dispatcher.Signal(organizationId, accountId, ct);
                }

                _markerPump?.Signal(organizationId, accountId, ct);
            }
        }
        finally
        {
            _ = _sweepGate.Release();
        }
    }

    private void OnBecameSendable(OrganizationId organizationId, Guid channelAccountId)
    {
        if (_swept && !_sweepToken.IsCancellationRequested)
        {
            _dispatcher.Signal(organizationId, channelAccountId, _sweepToken);
        }
    }

    private Task StampServedAsync(IEnumerable<(OrganizationId OrganizationId, Guid ChannelAccountId)> served, CancellationToken ct)
        => ServedAccountStamp.RunAsync(
            served,
            _accounts.MarkChannelAccountsServedAsync,
            ex => _logger.SweepItemFailed("served", ex.GetType().Name),
            ct);

    private async Task RestoreRuntimesAsync(CancellationToken ct)
    {
        IReadOnlyList<(OrganizationId OrganizationId, Guid ChannelAccountId)> registered = await _channelRegistry
            .ListRegisteredChannelAccountsAsync(ChannelKind.ZaloPersonal, ct)
            .ConfigureAwait(false);
        List<(OrganizationId OrganizationId, Guid ChannelAccountId)> unmanaged = [];
        foreach ((OrganizationId organizationId, Guid accountId) in registered)
        {
            if (!_registry.IsManaged(accountId))
            {
                unmanaged.Add((organizationId, accountId));
            }
        }

        Dictionary<OrganizationId, IReadOnlyDictionary<Guid, EgressProxyBinding>> bindings = await this.ReadProxyBindingsAsync(registered, ct).ConfigureAwait(false);
        await this.RestartChangedProxiesAsync(registered, bindings, ct).ConfigureAwait(false);

        if (unmanaged.Count == 0)
        {
            return;
        }

        IReadOnlyList<AccountReadOutcome<OrganizationId, ChannelAccountRecord>> outcomes = await AccountSnapshotReader.ReadAsync(
                unmanaged,
                _accounts.ListChannelAccountsAsync,
                static a => a.Id,
                ct)
            .ConfigureAwait(false);
        foreach (AccountReadOutcome<OrganizationId, ChannelAccountRecord> outcome in outcomes)
        {
            OrganizationId organizationId = outcome.OrganizationId;
            Guid accountId = outcome.AccountId;
            try
            {
                if (outcome.Failure is not null)
                {
                    throw outcome.Failure;
                }

                ChannelAccountRecord? account = outcome.Record;
                if (account is { State: ChannelAccountState.Active or ChannelAccountState.Degraded or ChannelAccountState.Connecting })
                {
                    EgressProxyBinding? proxy = bindings.TryGetValue(organizationId, out IReadOnlyDictionary<Guid, EgressProxyBinding>? assigned)
                        && assigned.TryGetValue(accountId, out EgressProxyBinding binding)
                            ? binding
                            : null;
                    _ = await _registry.ResumeAsync(organizationId, accountId, ct, proxy).ConfigureAwait(false);
                }
                else if (account is { State: ChannelAccountState.NeedsRelogin or ChannelAccountState.Disabled })
                {
                    // A removed runtime no longer drains its account's jobs; fail them here so they are not left pending.
                    await _sender.FailPendingAsync(organizationId, accountId, ct).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                _logger.SweepItemFailed("restore", ex.GetType().Name);
            }
        }
    }

    private async Task<Dictionary<OrganizationId, IReadOnlyDictionary<Guid, EgressProxyBinding>>> ReadProxyBindingsAsync(
        IReadOnlyList<(OrganizationId OrganizationId, Guid ChannelAccountId)> registered,
        CancellationToken ct)
    {
        Dictionary<OrganizationId, IReadOnlyDictionary<Guid, EgressProxyBinding>> bindings = [];
        if (_proxies is null)
        {
            return bindings;
        }

        foreach ((OrganizationId organizationId, _) in registered)
        {
            if (bindings.ContainsKey(organizationId))
            {
                continue;
            }

            try
            {
                bindings[organizationId] = await _proxies.ListProxyBindingsAsync(organizationId, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                _logger.SweepItemFailed("proxies", ex.GetType().Name);
            }
        }

        return bindings;
    }

    // The assignment and the proxy's revision are compared, not a command: a rename or a check result changes neither.
    private async Task RestartChangedProxiesAsync(
        IReadOnlyList<(OrganizationId OrganizationId, Guid ChannelAccountId)> registered,
        Dictionary<OrganizationId, IReadOnlyDictionary<Guid, EgressProxyBinding>> bindings,
        CancellationToken ct)
    {
        foreach ((OrganizationId organizationId, Guid accountId) in registered)
        {
            if (_registry.AppliedProxy(accountId) is not { } applied
                || !bindings.TryGetValue(organizationId, out IReadOnlyDictionary<Guid, EgressProxyBinding>? assigned)
                || !assigned.TryGetValue(accountId, out EgressProxyBinding current)
                || current == applied)
            {
                continue;
            }

            try
            {
                // No job may meet the account between its two sessions: stop claiming, let the running pass finish.
                _registry.Retire(accountId);
                await _sender.WaitForPassAsync(accountId, ct).ConfigureAwait(false);
                await _registry.RestartForProxyAsync(organizationId, accountId, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                _logger.SweepItemFailed("proxies", ex.GetType().Name);
            }
        }
    }

    // Payloads are "<organization>:<id>[:<channelAccountId>]"; they are routing hints only, the sweep logic re-reads the tables.
    private async Task OnNotificationAsync(string channel, string payload, CancellationToken ct)
    {
        if (!NotificationPayload.TryReadOrganization(payload, out Guid organization))
        {
            return;
        }

        OrganizationId organizationId = new(organization);
        if (string.Equals(channel, CommandChannel, StringComparison.Ordinal))
        {
            await _commands.ProcessOrganizationAsync(organizationId, ct).ConfigureAwait(false);
        }
        else if (string.Equals(channel, OutboundChannel, StringComparison.Ordinal)
            && NotificationPayload.TryReadOutbound(payload, out _, out Guid accountId)
            && _registry.CanSend(accountId))
        {
            _dispatcher.Signal(organizationId, accountId, ct);
        }
        else if (_markerPump is not null
            && string.Equals(channel, MarkerChannel, StringComparison.Ordinal)
            && NotificationPayload.TryReadOutbound(payload, out _, out Guid markerAccountId)
            && _registry.IsManaged(markerAccountId))
        {
            _markerPump.Signal(organizationId, markerAccountId, ct);
        }
    }
}
