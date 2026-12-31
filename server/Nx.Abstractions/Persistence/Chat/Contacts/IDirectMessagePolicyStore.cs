// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Chat.Contacts;

/// <summary>
/// Organization-isolated persistence port for stranger direct-messaging privacy preferences.
/// </summary>
public interface IDirectMessagePolicyStore
{
    /// <summary>Returns whether <paramref name="memberId"/> accepts 1-1 direct messages from non-friend colleagues.</summary>
    Task<bool> GetAllowStrangerMessagesAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default);

    /// <summary>Updates whether <paramref name="memberId"/> accepts 1-1 direct messages from non-friend colleagues.</summary>
    Task SetAllowStrangerMessagesAsync(
        OrganizationId organizationId,
        MemberId memberId,
        bool allowStrangerMessages,
        CancellationToken ct = default);
}
