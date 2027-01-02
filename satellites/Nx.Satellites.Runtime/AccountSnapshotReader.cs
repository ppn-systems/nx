// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;

namespace Nx.Satellites.Runtime;

/// <summary>The result of reading one registered account through <see cref="AccountSnapshotReader"/>.</summary>
/// <param name="OrganizationId">The organization the account is registered under.</param>
/// <param name="AccountId">The registered account identifier.</param>
/// <param name="Record">The account record, or <see langword="null"/> when the organization listing did not contain it.</param>
/// <param name="Failure">The exception thrown by the organization listing, or <see langword="null"/> when it succeeded.</param>
public readonly record struct AccountReadOutcome(OrganizationId OrganizationId, Guid AccountId, ChannelAccountRecord? Record, Exception? Failure);

/// <summary>Reads the accounts of a sweep once per organization instead of once per account.</summary>
public static class AccountSnapshotReader
{
    /// <summary>
    /// Reads every registered account, listing each distinct organization at most once. A failing listing marks only that
    /// organization's accounts as failed; cancellation of <paramref name="ct"/> propagates.
    /// </summary>
    /// <param name="registered">The registered accounts, in the order the outcomes are returned.</param>
    /// <param name="accounts">The store that lists the accounts of an organization.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>One outcome per registered account, in input order.</returns>
    public static async Task<IReadOnlyList<AccountReadOutcome>> ReadAsync(
        IReadOnlyList<(OrganizationId OrganizationId, Guid ChannelAccountId)> registered,
        IChannelAccountStore accounts,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(registered);
        ArgumentNullException.ThrowIfNull(accounts);

        List<AccountReadOutcome> outcomes = new(registered.Count);
        Dictionary<OrganizationId, (Dictionary<Guid, ChannelAccountRecord>? Records, Exception? Failure)> cache = [];
        foreach ((OrganizationId organizationId, Guid accountId) in registered)
        {
            if (!cache.TryGetValue(organizationId, out (Dictionary<Guid, ChannelAccountRecord>? Records, Exception? Failure) entry))
            {
                try
                {
                    IReadOnlyList<ChannelAccountRecord> listed = await accounts.ListChannelAccountsAsync(organizationId, ct).ConfigureAwait(false);
                    Dictionary<Guid, ChannelAccountRecord> map = [];
                    foreach (ChannelAccountRecord record in listed)
                    {
                        map[record.Id] = record;
                    }

                    entry = (map, null);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    entry = (null, ex);
                }

                cache[organizationId] = entry;
            }

            ChannelAccountRecord? found = null;
            _ = entry.Records?.TryGetValue(accountId, out found);
            outcomes.Add(new AccountReadOutcome(organizationId, accountId, found, entry.Failure));
        }

        return outcomes;
    }
}
