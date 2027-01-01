// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;

namespace Nx.Host.Internal;

/// <summary>
/// Timed work over items that come due: each pass lists the due ones of an organization and fires them one by one. What has
/// fired is recorded by the store, so nothing fires twice.
/// </summary>
/// <typeparam name="TDue">A due item, which is also the place a later pass goes on after.</typeparam>
/// <typeparam name="TFired">What firing one gives to tell others about.</typeparam>
internal abstract class DueWorker<TDue, TFired>(
    Func<CancellationToken, Task<IReadOnlyList<OrganizationId>>> listOrganizations,
    TimeProvider time)
    where TDue : struct
    where TFired : class
{
    internal static readonly TimeSpan Interval = OrganizationLoop.Interval;

    /// <summary>How many due items of one organization a pass reads.</summary>
    internal const int MaxHandledPerPass = 200;

    /// <summary>After this many failed items a pass leaves the organization until the next one.</summary>
    internal const int MaxFailedPerPass = 20;

    // Where the next pass of an organization goes on, after one that stopped on failures.
    private readonly Dictionary<OrganizationId, TDue> _resumeAfter = [];

    public Task RunAsync(CancellationToken ct) => OrganizationLoop.RunAsync(time, Interval, this.RunPassAsync, ct);

    internal Task RunPassAsync(CancellationToken ct)
        => OrganizationLoop.PassAsync(listOrganizations, this.FireDueAsync, this.PassFailed, ct);

    /// <summary>Lists the due items, oldest first, from behind <paramref name="after"/> when it is given.</summary>
    protected abstract Task<IReadOnlyList<TDue>> ListDueAsync(OrganizationId organization, DateTimeOffset now, TDue? after, int limit, CancellationToken ct);

    /// <summary>Fires one item; <see langword="null"/> when there is nothing to tell.</summary>
    protected abstract Task<TFired?> FireAsync(OrganizationId organization, TDue due, DateTimeOffset now, CancellationToken ct);

    /// <summary>Tells about what fired. It is committed by then, so this is not cancelled with the worker.</summary>
    protected abstract Task TellAsync(OrganizationId organization, TDue due, TFired fired);

    protected abstract void PassFailed(Guid organizationId, string exceptionType);

    protected abstract void ItemFailed(OrganizationId organization, TDue due, string exceptionType);

    // Oldest due first. A pass that stops on failures is gone on with after the last one, so that items that fail every
    // time do not hold back those behind them; the pass after the end starts with the oldest again.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "An item that fails must not hold back the later ones.")]
    private async Task FireDueAsync(OrganizationId organization, CancellationToken ct)
    {
        TDue? after = _resumeAfter.TryGetValue(organization, out TDue resume) ? resume : null;
        IReadOnlyList<TDue> due = await this.ListDueAsync(organization, time.GetUtcNow(), after, MaxHandledPerPass, ct).ConfigureAwait(false);
        _ = _resumeAfter.Remove(organization);

        int failed = 0;
        for (int i = 0; i < due.Count && failed < MaxFailedPerPass; i++)
        {
            TFired? fired;
            try
            {
                fired = await this.FireAsync(organization, due[i], time.GetUtcNow(), ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
            {
                this.ItemFailed(organization, due[i], ex.GetType().Name);
                if (++failed == MaxFailedPerPass)
                {
                    _resumeAfter[organization] = due[i];
                }

                continue;
            }

            if (fired is not null)
            {
                await this.TellAsync(organization, due[i], fired).ConfigureAwait(false);
            }
        }
    }
}
