// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Chat;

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

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="senderId"/> may send a 1-1 direct message to
    /// <paramref name="recipientId"/> (either they are friends or the recipient allows stranger messages).
    /// </summary>
    Task<bool> CanSendDirectMessageAsync(
        OrganizationId organizationId,
        MemberId senderId,
        MemberId recipientId,
        CancellationToken ct = default);
}
