// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Friends;
using Nx.Domain.Omnichannel.Inbound;

namespace Nx.Abstractions.Persistence.Omnichannel.Inbound;

/// <summary>
/// Persistence port that applies one inbound provider message exactly once.
/// Every tenant method takes <see cref="OrganizationId"/> first and runs under forced row-level security.
/// </summary>
public interface IInboundMessageStore
{
    /// <summary>Applies one inbound provider message exactly once (identity, contact, conversation, message) in one transaction.</summary>
    /// <remarks>
    /// A blank <see cref="InboundMessageInput.DisplayName"/> means the provider gave no name: it renames neither the identity nor
    /// the contact, and only a new direct contact and identity are named by the thread id. A name from a customer renames the
    /// identity; it renames a merged contact only while that contact's name is the thread id of one of its identities.
    /// </remarks>
    Task<ApplyInboundResult> ApplyInboundMessageAsync(OrganizationId organizationId, InboundMessageInput input, CancellationToken ct = default);

    /// <summary>Applies one friend event of a channel account in one transaction: the card, its message and the stranger mark.</summary>
    /// <remarks>
    /// Only a request of the other person can create a contact and a conversation; every other event changes what is there
    /// and nothing for a person nobody knows. A request a card already stands for stores nothing.
    /// </remarks>
    Task<ApplyInboundResult> ApplyFriendEventAsync(OrganizationId organizationId, InboundFriendEventInput input, CancellationToken ct = default);
}
