// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;

namespace Nx.Abstractions.Persistence.Omnichannel;

/// <summary>
/// Persistence port for omnichannel conversations, member read positions, assignees and state.
/// Every tenant method takes <see cref="OrganizationId"/> first and runs under forced row-level security.
/// </summary>
public interface IConversationStore
{
    /// <summary>Gets one conversation, or <see langword="null"/>.</summary>
    Task<ConversationRecord?> GetConversationAsync(OrganizationId organizationId, Guid conversationId, CancellationToken ct = default);

    /// <summary>
    /// Lists recent conversations with the member's read position, unread count, and last-message preview.
    /// With <paramref name="applyVisibility"/> the inbox visibility mode of each channel account is enforced for the member.
    /// </summary>
    Task<IReadOnlyList<ConversationSummary>> ListConversationsForMemberAsync(
        OrganizationId organizationId,
        MemberId memberId,
        int limit,
        bool applyVisibility = false,
        CancellationToken ct = default);

    /// <summary>Gets one conversation summary for a member, or <see langword="null"/>.</summary>
    Task<ConversationSummary?> GetConversationSummaryAsync(
        OrganizationId organizationId,
        MemberId memberId,
        Guid conversationId,
        CancellationToken ct = default);

    /// <summary>
    /// Advances the member's read position monotonically (<c>GREATEST</c>), clamped to the conversation head.
    /// Returns the stored position, or <see langword="null"/> when the conversation does not exist.
    /// </summary>
    Task<long?> MarkConversationReadAsync(
        OrganizationId organizationId,
        Guid conversationId,
        MemberId memberId,
        long upToSeq,
        CancellationToken ct = default);

    /// <summary>
    /// Replaces the assignees; returns the ones it replaced, read under the row lock of the replacement, or
    /// <see langword="null"/> when the conversation does not exist. Each member it adds, except
    /// <paramref name="actingMemberId"/>, gets a push row in the same transaction.
    /// </summary>
    Task<IReadOnlyList<Guid>?> SetConversationAssigneesAsync(
        OrganizationId organizationId,
        Guid conversationId,
        IReadOnlyList<Guid> assigneeMemberIds,
        MemberId actingMemberId,
        CancellationToken ct = default);
}
