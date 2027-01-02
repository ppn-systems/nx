// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Contacts;
using Nx.Domain.Omnichannel.Conversations;

namespace Nx.Abstractions.Omnichannel.Contacts;

/// <summary>
/// Pushes changes of contacts to connected agents. Implementations deliver only after the change committed
/// and are best-effort: clients converge through the sync operations.
/// </summary>
public interface IContactRealtimeNotifier
{
    /// <summary>
    /// Publishes a changed contact (name or phone) and, for each of its conversations, the conversation honouring per-connection visibility. The phone is personal data and only reaches
    /// connections allowed to see at least one of the contact's conversations.
    /// </summary>
    Task PublishChannelContactChangedAsync(
        OrganizationId organizationId,
        ContactProfile contact,
        IReadOnlyList<ConversationSummary> conversations,
        CancellationToken ct = default);
}
