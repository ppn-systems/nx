// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Conversations;

namespace Nx.Abstractions.Persistence.Omnichannel.Conversations;

/// <summary>Outcome of recording a marker intent.</summary>
public enum ConversationMarkerRecordResult : byte
{
    /// <summary>The effective value and the push row were written.</summary>
    Recorded = 0,

    /// <summary>The conversation does not exist in the organization.</summary>
    ConversationNotFound = 1,

    /// <summary>The conversation's channel account has no provider uid yet, so nothing can be pushed.</summary>
    AccountNotLinked = 2,
}

/// <summary>
/// Host-side persistence port of conversation markers (pin, mute, manual unread): records the intent as the effective Nx value
/// and as a pending push row (latest intent wins). Every method is scoped by organization.
/// </summary>
public interface IConversationMarkerStore
{
    /// <summary>Records one marker change as the effective value and as the pending push intent of its conversation and kind.</summary>
    Task<ConversationMarkerRecordResult> RecordMarkerIntentAsync(
        OrganizationId organizationId,
        Guid conversationId,
        ConversationMarkerChange change,
        MemberId requestedBy,
        CancellationToken ct = default);

    /// <summary>Reads the effective marker state of a conversation, or <see langword="null"/> when no marker was ever written.</summary>
    Task<ConversationMarkerState?> GetMarkerStateAsync(OrganizationId organizationId, Guid conversationId, CancellationToken ct = default);
}
