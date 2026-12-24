// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Satellites.Runtime;

/// <summary>Tells the database which channel accounts a connector serves, with one statement per organization.</summary>
public static class ServedAccountStamp
{
    /// <summary>
    /// Calls <paramref name="stamp"/> once for each organization of <paramref name="served"/>. A failing organization is
    /// reported to <paramref name="onFailure"/> and the others are still stamped; cancellation of <paramref name="ct"/>
    /// propagates.
    /// </summary>
    /// <typeparam name="TOrganization">The organization identifier type.</typeparam>
    /// <param name="served">The accounts this process serves.</param>
    /// <param name="stamp">Stamps the accounts of one organization.</param>
    /// <param name="onFailure">Receives the failure of one organization.</param>
    /// <param name="ct">The cancellation token.</param>
    public static async Task RunAsync<TOrganization>(
        IEnumerable<(TOrganization OrganizationId, Guid ChannelAccountId)> served,
        Func<TOrganization, IReadOnlyList<Guid>, CancellationToken, Task> stamp,
        Action<Exception> onFailure,
        CancellationToken ct)
        where TOrganization : notnull
    {
        ArgumentNullException.ThrowIfNull(served);
        ArgumentNullException.ThrowIfNull(stamp);
        ArgumentNullException.ThrowIfNull(onFailure);

        foreach (IGrouping<TOrganization, Guid> organization in served.GroupBy(static a => a.OrganizationId, static a => a.ChannelAccountId))
        {
            try
            {
                await stamp(organization.Key, [.. organization], ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                onFailure(ex);
            }
        }
    }
}
