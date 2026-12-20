// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Messenger.Inbound;
using Nx.Connector.Messenger.Internal;
using Nx.Connector.Messenger.Outbound;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Satellites.Runtime;

namespace Nx.Connector.Messenger.Runtime;

/// <summary>
/// Long-running loop of the connector: one LISTEN connection (catch-up sweep on every (re)connect) and a periodic
/// fallback sweep. Everything it does is driven by PostgreSQL tables; it never talks to Nx.Host.
/// </summary>
internal sealed class MessengerConnectorSupervisor
{
    public const string OutboundChannel = "nx_omni_outbound";
    public const string InboundChannel = "nx_omni_inbound";

    private static readonly TimeSpan s_shutdownBudget = TimeSpan.FromSeconds(10);

    private readonly IChannelRegistryStore _registry;
    private readonly IChannelAccountStore _accounts;
    private readonly IPostgresNotificationListener _listener;
    private readonly MessengerOutboundSender _sender;
    private readonly AccountPassPump<OrganizationId> _dispatcher;
    private readonly IMessengerMediaSignal _media;
    private readonly TimeSpan _sweepInterval;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private IReadOnlyDictionary<Guid, OrganizationId> _managed = new Dictionary<Guid, OrganizationId>();

    // Accounts whose inbound attachments are re-hosted: every registered account that is not Disabled.
    private IReadOnlyDictionary<Guid, OrganizationId> _mediaAccounts = new Dictionary<Guid, OrganizationId>();

    public MessengerConnectorSupervisor(
        IChannelRegistryStore registry,
        IChannelAccountStore accounts,
        IPostgresNotificationListener listener,
        MessengerOutboundSender sender,
        IMessengerMediaSignal media,
        TimeSpan sweepInterval,
        TimeProvider time,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(listener);
        ArgumentNullException.ThrowIfNull(sender);
        ArgumentNullException.ThrowIfNull(media);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _registry = registry;
        _accounts = accounts;
        _listener = listener;
        _sender = sender;
        _dispatcher = new AccountPassPump<OrganizationId>(
            sender.ProcessAccountAsync,
            (accountId, ex) => logger.OutboundPumpFailed(accountId, ex.GetType().Name));
        _media = media;
        _sweepInterval = sweepInterval;
        _time = time;
        _logger = logger;
    }

    /// <summary>Observer for the notification listener's failures: logs the exception type name only.</summary>
    internal static Action<Exception> CreateListenerErrorObserver(ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        return ex => logger.ListenerFailed(ex.GetType().Name);
    }

    internal AccountPassPump<OrganizationId> Dispatcher => _dispatcher;

    /// <summary>Runs until <paramref name="ct"/> is cancelled, then waits up to 10 seconds for running pumps.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        Task listen = _listener.RunAsync([OutboundChannel, InboundChannel], this.OnNotificationAsync, this.SweepAsync, ct);
        Task periodic = PeriodicSweep.RunAsync(_sweepInterval, _time, this.SweepAsync, _logger.SweepFailed, ct);
        try
        {
            await Task.WhenAll(listen, periodic).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutdown requested.
        }
        finally
        {
            try
            {
                await Task.WhenAll(_dispatcher.WhenIdleAsync(), _media.WhenIdleAsync()).WaitAsync(s_shutdownBudget, CancellationToken.None).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // Bounded by the shutdown budget; unfinished never-started jobs are recovered by the lease sweep.
            }
        }
    }

    /// <summary>One full pass: signal active Facebook Page accounts, fail the queue of inactive ones.</summary>
    public async Task SweepAsync(CancellationToken ct)
    {
        IReadOnlyDictionary<Guid, OrganizationId> previous = _managed;
        IReadOnlyDictionary<Guid, OrganizationId> previousMedia = _mediaAccounts;
        Dictionary<Guid, OrganizationId> next = [];
        Dictionary<Guid, OrganizationId> nextMedia = [];
        IReadOnlyList<(OrganizationId OrganizationId, Guid ChannelAccountId)> registered = await _registry
            .ListRegisteredChannelAccountsAsync(ChannelKind.FacebookPage, ct)
            .ConfigureAwait(false);
        IReadOnlyList<AccountReadOutcome<OrganizationId, ChannelAccountRecord>> outcomes = await AccountSnapshotReader.ReadAsync(
                registered,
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
                if (account is not null and not { State: ChannelAccountState.Disabled })
                {
                    // Meta does not redeliver, so every non-Disabled account still gets its attachments re-hosted.
                    nextMedia[accountId] = organizationId;
                    _media.Signal(organizationId, accountId, ct);
                }

                if (account is { State: ChannelAccountState.Active })
                {
                    next[accountId] = organizationId;
                    _dispatcher.Signal(organizationId, accountId, ct);
                }
                else if (account is { State: ChannelAccountState.NeedsRelogin or ChannelAccountState.Disabled })
                {
                    await _sender.FailPendingAsync(organizationId, accountId, ct).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                _logger.SweepItemFailed("outbound", ex.GetType().Name);
                if (previous.TryGetValue(accountId, out OrganizationId known))
                {
                    next[accountId] = known;
                }

                if (previousMedia.TryGetValue(accountId, out OrganizationId knownMedia))
                {
                    nextMedia[accountId] = knownMedia;
                }
            }
        }

        _managed = next;
        _mediaAccounts = nextMedia;
    }

    // Outbound payloads are "<organization>:<job>:<channelAccountId>"; inbound payloads are "<organization>:<eventId>". They are routing hints only, the
    // sweep re-reads the tables. Never awaits a send or a download: the dispatchers run the pumps in the background.
    internal Task OnNotificationAsync(string channel, string payload, CancellationToken ct)
    {
        if (string.Equals(channel, InboundChannel, StringComparison.Ordinal))
        {
            this.SignalMediaForOrganization(payload, ct);
            return Task.CompletedTask;
        }

        if (!string.Equals(channel, OutboundChannel, StringComparison.Ordinal))
        {
            return Task.CompletedTask;
        }

        string[] parts = payload.Split(':');
        if (parts.Length >= 3
            && Guid.TryParse(parts[0], CultureInfo.InvariantCulture, out Guid organization)
            && Guid.TryParse(parts[2], CultureInfo.InvariantCulture, out Guid accountId)
            && _managed.TryGetValue(accountId, out OrganizationId managedOrganization)
            && managedOrganization == new OrganizationId(organization))
        {
            _dispatcher.Signal(managedOrganization, accountId, ct);
        }

        return Task.CompletedTask;
    }

    private void SignalMediaForOrganization(string payload, CancellationToken ct)
    {
        string[] parts = payload.Split(':');
        if (parts.Length < 2 || !Guid.TryParse(parts[0], CultureInfo.InvariantCulture, out Guid organization))
        {
            return;
        }

        OrganizationId organizationId = new(organization);
        foreach (KeyValuePair<Guid, OrganizationId> account in _mediaAccounts)
        {
            if (account.Value == organizationId)
            {
                _media.Signal(organizationId, account.Key, ct);
            }
        }
    }
}
