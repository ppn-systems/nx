// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Connector.Messenger.Inbound;
using Nx.Connector.Messenger.Internal;
using Nx.Connector.Messenger.Outbound;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Satellites.Runtime;
using Nx.Satellites.Runtime.Hosting;

namespace Nx.Connector.Messenger.Runtime;

/// <summary>
/// Long-running loop of the connector: one LISTEN connection (catch-up sweep on every (re)connect) and a periodic
/// fallback sweep. Everything it does is driven by PostgreSQL tables; it never talks to Nx.Host.
/// </summary>
internal sealed class MessengerConnectorSupervisor
{
    public const string OutboundChannel = "nx_omni_outbound";
    public const string MediaChannel = "nx_omni_media";

    private readonly IChannelRegistryStore _registry;
    private readonly IChannelAccountStore _accounts;
    private readonly IPostgresNotificationListener _listener;
    private readonly MessengerOutboundDelivery _sender;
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
        MessengerOutboundDelivery sender,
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
        return ConnectorRunLoop.ListenerErrorObserver(logger.ListenerFailed);
    }

    internal AccountPassPump<OrganizationId> OutboundPump => _dispatcher;

    /// <summary>Runs until <paramref name="ct"/> is cancelled, then waits for running pumps (see <see cref="ShutdownTiming"/>).</summary>
    public Task RunAsync(CancellationToken ct)
        => new ConnectorRunLoop(
            _listener,
            [OutboundChannel, MediaChannel],
            this.OnNotificationAsync,
            this.SweepAsync,
            _sweepInterval,
            _time,
            ex => _logger.SweepFailed(ErrorDescription.Of(ex)),
            () => Task.WhenAll(_dispatcher.WhenIdleAsync(), _media.WhenIdleAsync())).RunAsync(ct);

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

        // Before any account is handled: this process serves every account it read that is not Disabled.
        await ServedAccountStamp.RunAsync(
            outcomes
                .Where(static o => o.Record is not null and not { State: ChannelAccountState.Disabled })
                .Select(static o => (o.OrganizationId, o.AccountId)),
            _accounts.MarkChannelAccountsServedAsync,
            ex => _logger.SweepItemFailed("served", ex.GetType().Name),
            ct).ConfigureAwait(false);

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

    // Both payloads are "<organization>:<job or event>:<channelAccountId>". They are routing hints only, the sweep re-reads
    // the tables. The media channel carries only events with a file to fetch, of any platform, so an account this process does
    // not serve is ignored. Never awaits a send or a download: the dispatchers run the pumps in the background.
    internal Task OnNotificationAsync(string channel, string payload, CancellationToken ct)
    {
        if (string.Equals(channel, MediaChannel, StringComparison.Ordinal))
        {
            if (TryReadServed(payload, _mediaAccounts, out OrganizationId organizationId, out Guid accountId))
            {
                _media.Signal(organizationId, accountId, ct);
            }
        }
        else if (string.Equals(channel, OutboundChannel, StringComparison.Ordinal)
            && TryReadServed(payload, _managed, out OrganizationId organizationId, out Guid accountId))
        {
            _dispatcher.Signal(organizationId, accountId, ct);
        }

        return Task.CompletedTask;
    }

    private static bool TryReadServed(
        string payload,
        IReadOnlyDictionary<Guid, OrganizationId> served,
        out OrganizationId organizationId,
        out Guid accountId)
    {
        if (NotificationPayload.TryReadOutbound(payload, out Guid organization, out accountId)
            && served.TryGetValue(accountId, out organizationId)
            && organizationId == new OrganizationId(organization))
        {
            return true;
        }

        organizationId = default;
        return false;
    }
}
