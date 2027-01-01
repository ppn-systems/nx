// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Realtime;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Sessions;

namespace Nx.Application.Identity.Sessions;

/// <summary>
/// One pass over the open connections of this host: an open connection counts as use of its session, and the connections of
/// a session that has ended are closed.
/// </summary>
public sealed class OpenSessionPass
{
    /// <summary>
    /// Time between passes, and so the longest a connection outlives its session. One hour is one statement per organization
    /// with open connections, and small beside lifetimes of days.
    /// </summary>
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    /// <summary>
    /// The idle expiry is written only once it has fallen this far behind, so a session is written at most about once a day.
    /// Near the absolute expiry, where the idle expiry can move no further, the last-seen time is written at the same rate.
    /// </summary>
    public static readonly TimeSpan RenewAfter = TimeSpan.FromDays(1);

    private readonly IOrganizationStore _organizationStore;
    private readonly IDeviceSessionStore _sessionStore;
    private readonly IOpenSessionConnections _connections;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;

    /// <summary>Initializes a new <see cref="OpenSessionPass"/>.</summary>
    public OpenSessionPass(
        IOrganizationStore organizationStore,
        IDeviceSessionStore sessionStore,
        IOpenSessionConnections connections,
        TimeProvider timeProvider,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(organizationStore);
        ArgumentNullException.ThrowIfNull(sessionStore);
        ArgumentNullException.ThrowIfNull(connections);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);
        _organizationStore = organizationStore;
        _sessionStore = sessionStore;
        _connections = connections;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>Runs the pass. A failing organization is logged and does not stop the others.</summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "One failing organization must not block the others.")]
    public async Task RunOnceAsync(CancellationToken ct = default)
    {
        foreach (IGrouping<OrganizationId, OpenSession> organization in _connections.ListOpenSessions().GroupBy(static s => s.OrganizationId))
        {
            try
            {
                await this.RunOrganizationAsync(organization.Key, [.. organization], ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _logger.OpenSessionPassFailed(organization.Key.Value, ex.GetType().Name);
            }
        }
    }

    private async Task RunOrganizationAsync(OrganizationId organizationId, OpenSession[] sessions, CancellationToken ct)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        OrganizationRecord? record = await _organizationStore.GetOrganizationAsync(organizationId, ct).ConfigureAwait(false);
        TimeSpan idle = (record?.SignInRules ?? SignInRules.Default).IdleLifetime;
        DateTimeOffset renewed = now + idle;

        // An idle rule of a day or two is written more often, so that it cannot run out between two writes.
        TimeSpan renewAfter = idle / 2 < RenewAfter ? idle / 2 : RenewAfter;

        IReadOnlyList<DeviceSessionId> live = await _sessionStore
            .RenewOpenSessionsAsync(organizationId, [.. sessions.Select(static s => s.SessionId)], now, renewed, renewed - renewAfter, ct)
            .ConfigureAwait(false);

        HashSet<DeviceSessionId> alive = [.. live];
        foreach (OpenSession session in sessions)
        {
            if (!alive.Contains(session.SessionId))
            {
                await _connections.CloseSessionAsync(session, ct).ConfigureAwait(false);
            }
        }
    }
}
