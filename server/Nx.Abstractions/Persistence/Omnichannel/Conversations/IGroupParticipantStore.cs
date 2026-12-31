// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Conversations;

namespace Nx.Abstractions.Persistence.Omnichannel.Conversations;

/// <summary>
/// Read port listing the people who have written in a group conversation. Nothing is stored for it: the list is derived from inbound group messages.
/// </summary>
public interface IGroupParticipantStore
{
    /// <summary>
    /// Lists the participants of one conversation of kind group in the organization, newest activity first, one row per sender.
    /// An anonymised sender is never listed. Any other conversation kind or organization yields an empty list.
    /// </summary>
    Task<IReadOnlyList<GroupParticipant>> ListAsync(
        OrganizationId organizationId,
        Guid conversationId,
        int limit,
        CancellationToken ct = default);

    /// <summary>
    /// Returns the subset of <paramref name="providerUserIds"/> that are known senders of the conversation: the same predicates as
    /// <see cref="ListAsync"/> (inbound group messages of this organization with a stored sender id and display name), without the list cap.
    /// An anonymised sender, another conversation, another organization or a non-group conversation yields nothing for that id.
    /// </summary>
    Task<IReadOnlyList<string>> FilterKnownSendersAsync(
        OrganizationId organizationId,
        Guid conversationId,
        IReadOnlyList<string> providerUserIds,
        CancellationToken ct);
}
