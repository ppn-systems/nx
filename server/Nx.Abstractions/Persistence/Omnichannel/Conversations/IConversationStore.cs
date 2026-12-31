// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Conversations;

namespace Nx.Abstractions.Persistence.Omnichannel.Conversations;

/// <summary>A conversation with what the routing settings of its channel account say about who may see and answer it.</summary>
/// <param name="Conversation">The conversation.</param>
/// <param name="Visibility">Inbox visibility mode of the channel account.</param>
/// <param name="Mode">Distribution mode of the channel account.</param>
/// <param name="AutoAssignFirstReplier">Whether the first replier is assigned in self-claim mode.</param>
public sealed record RoutedConversation(ConversationRecord Conversation, VisibilityMode Visibility, RoutingMode Mode, bool AutoAssignFirstReplier);

/// <summary>
/// Persistence port for omnichannel conversations, member read positions, assignees and state.
/// Every tenant method takes <see cref="OrganizationId"/> first and runs under forced row-level security.
/// </summary>
public interface IConversationStore
{
    /// <summary>Gets one conversation, or <see langword="null"/>.</summary>
    Task<ConversationRecord?> GetConversationAsync(OrganizationId organizationId, Guid conversationId, CancellationToken ct = default);

    /// <summary>
    /// Gets one conversation with the routing settings of its account in one read, or <see langword="null"/>. An account
    /// without a settings row has the values of <c>RoutingSettings.CreateDefault</c>.
    /// </summary>
    Task<RoutedConversation?> GetRoutedConversationAsync(OrganizationId organizationId, Guid conversationId, CancellationToken ct = default);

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
