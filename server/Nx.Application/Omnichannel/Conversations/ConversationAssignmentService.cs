// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Conversations;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Application.Chat;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;

namespace Nx.Application.Omnichannel.Conversations;

/// <summary>Omnichannel conversation assignment: who is in charge of a conversation. Permissions are re-checked for every operation.</summary>
public sealed class ConversationAssignmentService : IConversationAssignmentService
{
    private const int MaxAssignees = 20;

    private readonly IConversationStore _conversations;
    private readonly IChannelAccountStore _accounts;
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly CallerAccessGuard _guard;
    private readonly ConversationEventPublisher _publisher;

    /// <summary>Initializes a new <see cref="ConversationAssignmentService"/>.</summary>
    public ConversationAssignmentService(
        IConversationStore conversations,
        IChannelAccountStore accounts,
        IMemberDirectoryReader memberDirectory,
        CallerAccessGuard guard,
        ConversationEventPublisher publisher)
    {
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(publisher);

        _conversations = conversations;
        _accounts = accounts;
        _memberDirectory = memberDirectory;
        _guard = guard;
        _publisher = publisher;
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetAssigneesAsync(
        RequestContext context,
        Guid conversationId,
        IReadOnlyList<Guid> assigneeMemberIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(assigneeMemberIds);

        bool mayAssign = CallerAccessGuard.MayAssign(context);
        OpStatus gate = await _guard
            .RequirePermissionAsync(context, mayAssign ? Permissions.OmnichannelConversationAssign : Permissions.OmnichannelConversationRead, ct)
            .ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        if (!mayAssign && !await this.IsAccountManagerAsync(context, conversationId, ct).ConfigureAwait(false))
        {
            return OpStatus.Forbidden;
        }

        if (conversationId == Guid.Empty || assigneeMemberIds.Count > MaxAssignees)
        {
            return OpStatus.Invalid;
        }

        List<MemberId> candidates = new(assigneeMemberIds.Count);
        for (int i = 0; i < assigneeMemberIds.Count; i++)
        {
            candidates.Add(new MemberId(assigneeMemberIds[i]));
        }

        ConversationRecord? conversation = await _conversations
            .GetConversationAsync(context.OrganizationId, conversationId, ct)
            .ConfigureAwait(false);
        HashSet<MemberId> present = [];
        foreach (Guid assignee in conversation?.AssigneeMemberIds ?? [])
        {
            _ = present.Add(new MemberId(assignee));
        }

        (OpStatus validation, List<MemberId> active) = await OrganizationMemberValidator
            .ValidateReplacementMembersAsync(_memberDirectory, context.OrganizationId, candidates, present, ct)
            .ConfigureAwait(false);
        if (validation != OpStatus.Ok)
        {
            return validation == OpStatus.Forbidden ? OpStatus.Invalid : validation;
        }

        List<Guid> ids = new(active.Count);
        for (int i = 0; i < active.Count; i++)
        {
            ids.Add(active[i].Value);
        }

        IReadOnlyList<Guid>? replaced = await _conversations
            .SetConversationAssigneesAsync(context.OrganizationId, conversationId, ids, context.MemberId, ct)
            .ConfigureAwait(false);
        if (replaced is null)
        {
            return OpStatus.NotFound;
        }

        await _publisher.PublishConversationChangedAsync(context.OrganizationId, conversationId, ct).ConfigureAwait(false);

        // Without a change of assignees nobody lost it, and the event would only say that it is active.
        if (!new HashSet<Guid>(replaced).SetEquals(ids))
        {
            await _publisher.PublishConversationRemovedAsync(context.OrganizationId, conversationId, replaced, ct).ConfigureAwait(false);
        }

        return OpStatus.Ok;
    }

    /// <summary>
    /// Whether the caller is the appointed manager of the conversation's channel account. Unknown conversations and
    /// accounts answer <see langword="false"/> so a non-assigner learns nothing about existence. Visibility modes are not consulted.
    /// </summary>
    private async Task<bool> IsAccountManagerAsync(RequestContext context, Guid conversationId, CancellationToken ct)
    {
        if (conversationId == Guid.Empty)
        {
            return false;
        }

        ConversationRecord? conversation = await _conversations
            .GetConversationAsync(context.OrganizationId, conversationId, ct)
            .ConfigureAwait(false);
        if (conversation is null)
        {
            return false;
        }

        ChannelAccountRecord? account = await _accounts
            .GetChannelAccountAsync(context.OrganizationId, conversation.ChannelAccountId, ct)
            .ConfigureAwait(false);
        return account?.ManagerMemberId is { } manager && manager == context.MemberId;
    }
}
