// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.FollowUps;

namespace Nx.Host.Omnichannel;

/// <summary>
/// Fires the follow-ups whose time came: every <see cref="Interval"/>, and once at start-up. What has fired is recorded in
/// the database, so nothing fires twice; the member is told after the commit. Nothing is ever sent to a customer.
/// </summary>
internal sealed class FollowUpWorker(
    IFollowUpStore store,
    IFollowUpRealtimeNotifier realtime,
    Func<CancellationToken, Task<IReadOnlyList<OrganizationId>>> listOrganizations,
    TimeProvider time,
    ILogger logger)
{
    internal static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    /// <summary>How many due follow-ups of one organization a pass reads.</summary>
    internal const int MaxHandledPerPass = 200;

    /// <summary>After this many failed follow-ups a pass leaves the organization until the next one.</summary>
    internal const int MaxFailedPerPass = 20;

    private static readonly Action<ILogger, Guid, string, Exception?> s_passFailed = LoggerMessage.Define<Guid, string>(
        LogLevel.Warning,
        new EventId(2238, "FollowUpPassFailed"),
        "Follow-up pass failed OrganizationId={OrganizationId}, ErrorType={ErrorType}.");

    private static readonly Action<ILogger, Guid, Guid, string, Exception?> s_failed = LoggerMessage.Define<Guid, Guid, string>(
        LogLevel.Warning,
        new EventId(2239, "FollowUpFailed"),
        "Follow-up not fired OrganizationId={OrganizationId}, FollowUpId={FollowUpId}, ErrorType={ErrorType}.");

    // Where the next pass of an organization goes on, after one that stopped on failures.
    private readonly Dictionary<OrganizationId, DueFollowUp> _resumeAfter = [];

    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            using PeriodicTimer timer = new(Interval, time);
            do
            {
                await this.RunPassAsync(ct).ConfigureAwait(false);
            }
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutdown requested.
        }
    }

    /// <summary>One pass over every organization; one failing organization never stops the others.</summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A failing pass must not stop the periodic loop or the other organizations.")]
    internal async Task RunPassAsync(CancellationToken ct)
    {
        try
        {
            foreach (OrganizationId organization in await listOrganizations(ct).ConfigureAwait(false))
            {
                try
                {
                    await this.FireDueAsync(organization, ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
                {
                    s_passFailed(logger, organization.Value, ex.GetType().Name, null);
                }
            }
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            s_passFailed(logger, Guid.Empty, ex.GetType().Name, null);
        }
    }

    // Oldest due first. A pass that stops on failures is gone on with after the last one, so that follow-ups that fail
    // every time do not hold back those behind them; the pass after the end starts with the oldest again.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A follow-up that fails must not hold back the later ones.")]
    private async Task FireDueAsync(OrganizationId organization, CancellationToken ct)
    {
        DueFollowUp? after = _resumeAfter.TryGetValue(organization, out DueFollowUp resume) ? resume : null;
        IReadOnlyList<DueFollowUp> due = await store
            .ListDueAsync(organization, time.GetUtcNow(), after, MaxHandledPerPass, ct)
            .ConfigureAwait(false);
        _ = _resumeAfter.Remove(organization);

        int failed = 0;
        for (int i = 0; i < due.Count && failed < MaxFailedPerPass; i++)
        {
            FollowUpRecord? fired;
            try
            {
                fired = await store.FireAsync(organization, due[i].Id, time.GetUtcNow(), ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
            {
                s_failed(logger, organization.Value, due[i].Id, ex.GetType().Name, null);
                if (++failed == MaxFailedPerPass)
                {
                    _resumeAfter[organization] = due[i];
                }

                continue;
            }

            if (fired is not null)
            {
                // Committed: the publish is not cancelled with the worker.
                await realtime.PublishFollowUpDueAsync(organization, fired, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }
}
