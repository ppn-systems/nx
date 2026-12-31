// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Members;

namespace Nx.Application.Chat;

/// <summary>
/// Shared organization-scoped member status validation helper eliminating N+1 loop duplication across chat services.
/// </summary>
internal static class OrganizationMemberValidator
{
    public static async Task<MemberRecord?> GetActiveCallerAsync(
        IMemberDirectoryReader memberDirectory,
        RequestContext context,
        CancellationToken ct)
    {
        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return null;
        }

        MemberRecord? member = await memberDirectory
            .GetMemberAsync(context.OrganizationId, context.MemberId, ct)
            .ConfigureAwait(false);

        return member is not null && member.Status == MemberStatus.Active ? member : null;
    }

    public static async Task<(OpStatus Status, List<MemberId> ActiveMemberIds)> ValidateTargetMembersAsync(
        IMemberDirectoryReader memberDirectory,
        OrganizationId organizationId,
        IReadOnlyList<MemberId> candidateIds,
        bool rejectInactiveTargets,
        CancellationToken ct)
    {
        if (candidateIds.Count > ChatDomainPolicy.MaxMemberIdsPerRequest)
        {
            return (OpStatus.Invalid, []);
        }

        IReadOnlyDictionary<MemberId, MemberStatus> statuses = await ReadStatusesAsync(memberDirectory, organizationId, candidateIds, ct)
            .ConfigureAwait(false);

        return ValidateTargetMembers(candidateIds, statuses, rejectInactiveTargets);
    }

    /// <summary>
    /// Validates a list that replaces <paramref name="presentIds"/>. A present member who is no longer Active is neither
    /// refused nor returned among the active ids; every other candidate is held to the rule that rejects inactive targets.
    /// </summary>
    public static async Task<(OpStatus Status, List<MemberId> ActiveMemberIds)> ValidateReplacementMembersAsync(
        IMemberDirectoryReader memberDirectory,
        OrganizationId organizationId,
        IReadOnlyList<MemberId> candidateIds,
        IReadOnlySet<MemberId> presentIds,
        CancellationToken ct)
    {
        if (candidateIds.Count > ChatDomainPolicy.MaxMemberIdsPerRequest)
        {
            return (OpStatus.Invalid, []);
        }

        IReadOnlyDictionary<MemberId, MemberStatus> statuses = await ReadStatusesAsync(memberDirectory, organizationId, candidateIds, ct)
            .ConfigureAwait(false);

        List<MemberId> judged = new(candidateIds.Count);
        for (int i = 0; i < candidateIds.Count; i++)
        {
            MemberId candidate = candidateIds[i];
            bool keptInactive = presentIds.Contains(candidate)
                && statuses.TryGetValue(candidate, out MemberStatus status)
                && status != MemberStatus.Active;
            if (!keptInactive)
            {
                judged.Add(candidate);
            }
        }

        return ValidateTargetMembers(judged, statuses, true);
    }

    private static async Task<IReadOnlyDictionary<MemberId, MemberStatus>> ReadStatusesAsync(
        IMemberDirectoryReader memberDirectory,
        OrganizationId organizationId,
        IReadOnlyList<MemberId> candidateIds,
        CancellationToken ct)
    {
        // Only the distinct ids that precede the first empty id can ever be examined by the rule below, so only those are read.
        List<MemberId> lookup = new(candidateIds.Count);
        HashSet<MemberId> seen = [];
        for (int i = 0; i < candidateIds.Count; i++)
        {
            MemberId candidate = candidateIds[i];
            if (candidate.IsEmpty)
            {
                break;
            }

            if (seen.Add(candidate))
            {
                lookup.Add(candidate);
            }
        }

        return lookup.Count == 0
            ? new Dictionary<MemberId, MemberStatus>()
            : await memberDirectory
                .GetMemberStatusesAsync(organizationId, lookup, ct)
                .ConfigureAwait(false);
    }

    public static (OpStatus Status, List<MemberId> ActiveMemberIds) ValidateTargetMembers(
        IReadOnlyList<MemberId> candidateIds,
        IReadOnlyDictionary<MemberId, MemberStatus> knownStatuses,
        bool rejectInactiveTargets)
    {
        if (candidateIds.Count > ChatDomainPolicy.MaxMemberIdsPerRequest)
        {
            return (OpStatus.Invalid, []);
        }

        List<MemberId> activeIds = new(candidateIds.Count);
        HashSet<MemberId> seen = [];

        for (int i = 0; i < candidateIds.Count; i++)
        {
            MemberId candidate = candidateIds[i];
            if (candidate.IsEmpty)
            {
                return (OpStatus.Invalid, []);
            }

            if (!seen.Add(candidate))
            {
                continue;
            }

            if (!knownStatuses.TryGetValue(candidate, out MemberStatus status))
            {
                return (rejectInactiveTargets ? OpStatus.NotFound : OpStatus.Invalid, []);
            }

            if (status != MemberStatus.Active)
            {
                if (rejectInactiveTargets)
                {
                    return (OpStatus.Forbidden, []);
                }

                continue;
            }

            activeIds.Add(candidate);
        }

        return (OpStatus.Ok, activeIds);
    }
}
