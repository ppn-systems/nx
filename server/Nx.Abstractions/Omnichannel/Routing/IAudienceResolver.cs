// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Abstractions.Omnichannel.Routing;

/// <summary>Resolves who may see a conversation so realtime fan-out can filter per connection.</summary>
public interface IAudienceResolver
{
    /// <summary>Resolves the visibility mode and assignees of a conversation; fails open to <see cref="Audience.Everyone"/> only when the conversation no longer exists.</summary>
    Task<Audience> ResolveAsync(OrganizationId organizationId, Guid conversationId, CancellationToken ct = default);

    /// <summary>
    /// Resolves the audiences of the conversations of one change, keyed by conversation id. The records must have been
    /// read after the change committed, and the result is used for that change only. A conversation without an entry
    /// must be treated as visible to managers only.
    /// </summary>
    async Task<IReadOnlyDictionary<Guid, Audience>> ResolveManyAsync(
        OrganizationId organizationId,
        IReadOnlyList<ConversationRecord> conversations,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(conversations);

        Dictionary<Guid, Audience> audiences = new(conversations.Count);
        for (int i = 0; i < conversations.Count; i++)
        {
            audiences[conversations[i].Id] = await this.ResolveAsync(organizationId, conversations[i].Id, ct).ConfigureAwait(false);
        }

        return audiences;
    }
}
