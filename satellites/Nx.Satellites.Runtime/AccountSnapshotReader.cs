// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Satellites.Runtime;

/// <summary>The result of reading one registered account through <see cref="AccountSnapshotReader"/>.</summary>
/// <typeparam name="TOrganization">The organization identifier type.</typeparam>
/// <typeparam name="TRecord">The account record type.</typeparam>
/// <param name="OrganizationId">The organization the account is registered under.</param>
/// <param name="AccountId">The registered account identifier.</param>
/// <param name="Record">The account record, or <see langword="null"/> when the organization listing did not contain it.</param>
/// <param name="Failure">The exception thrown by the organization listing, or <see langword="null"/> when it succeeded.</param>
public readonly record struct AccountReadOutcome<TOrganization, TRecord>(TOrganization OrganizationId, Guid AccountId, TRecord? Record, Exception? Failure)
    where TRecord : class;

/// <summary>Reads the accounts of a sweep once per organization instead of once per account.</summary>
public static class AccountSnapshotReader
{
    /// <summary>
    /// Reads every registered account, calling <paramref name="listOrganization"/> at most once per distinct organization.
    /// A failing listing marks only that organization's accounts as failed; cancellation of <paramref name="ct"/> propagates.
    /// </summary>
    /// <typeparam name="TOrganization">The organization identifier type.</typeparam>
    /// <typeparam name="TRecord">The account record type.</typeparam>
    /// <param name="registered">The registered accounts, in the order the outcomes are returned.</param>
    /// <param name="listOrganization">Lists every account of one organization.</param>
    /// <param name="idOf">Extracts the account identifier from a record.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>One outcome per registered account, in input order.</returns>
    public static async Task<IReadOnlyList<AccountReadOutcome<TOrganization, TRecord>>> ReadAsync<TOrganization, TRecord>(
        IReadOnlyList<(TOrganization OrganizationId, Guid ChannelAccountId)> registered,
        Func<TOrganization, CancellationToken, Task<IReadOnlyList<TRecord>>> listOrganization,
        Func<TRecord, Guid> idOf,
        CancellationToken ct)
        where TOrganization : notnull
        where TRecord : class
    {
        ArgumentNullException.ThrowIfNull(registered);
        ArgumentNullException.ThrowIfNull(listOrganization);
        ArgumentNullException.ThrowIfNull(idOf);

        List<AccountReadOutcome<TOrganization, TRecord>> outcomes = new(registered.Count);
        Dictionary<TOrganization, (Dictionary<Guid, TRecord>? Records, Exception? Failure)> cache = [];
        foreach ((TOrganization organizationId, Guid accountId) in registered)
        {
            if (!cache.TryGetValue(organizationId, out (Dictionary<Guid, TRecord>? Records, Exception? Failure) entry))
            {
                try
                {
                    IReadOnlyList<TRecord> listed = await listOrganization(organizationId, ct).ConfigureAwait(false);
                    Dictionary<Guid, TRecord> map = [];
                    foreach (TRecord record in listed)
                    {
                        map[idOf(record)] = record;
                    }

                    entry = (map, null);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    entry = (null, ex);
                }

                cache[organizationId] = entry;
            }

            TRecord? found = null;
            _ = entry.Records?.TryGetValue(accountId, out found);
            outcomes.Add(new AccountReadOutcome<TOrganization, TRecord>(organizationId, accountId, found, entry.Failure));
        }

        return outcomes;
    }
}
