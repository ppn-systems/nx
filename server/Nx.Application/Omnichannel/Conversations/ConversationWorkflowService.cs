// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Application.Chat;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;

namespace Nx.Application.Omnichannel.Conversations;

/// <summary>Omnichannel conversation workflow service: assignees and state. Permissions are re-checked for every operation.</summary>
public sealed class ConversationWorkflowService : IConversationWorkflowService
{
    private const int MaxAssignees = 20;

    private readonly IConversationStore _conversations;
    private readonly IChannelAccountStore _accounts;
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly CallerAccessGuard _guard;
    private readonly ConversationEventPublisher _publisher;

    /// <summary>Initializes a new <see cref="ConversationWorkflowService"/>.</summary>
    public ConversationWorkflowService(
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

        bool mayAssign = CallerAccessGuard.HasAssign(context);
        OpStatus gate = await _guard
            .GateAsync(context, mayAssign ? Permissions.OmnichannelConversationAssign : Permissions.OmnichannelConversationRead, ct)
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

        (OpStatus validation, List<MemberId> active) = await OrganizationMemberValidator
            .ValidateTargetMembersAsync(_memberDirectory, context.OrganizationId, candidates, true, ct)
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

        bool updated = await _conversations
            .SetConversationAssigneesAsync(context.OrganizationId, conversationId, ids, ct)
            .ConfigureAwait(false);
        if (!updated)
        {
            return OpStatus.NotFound;
        }

        await _publisher.PublishConversationChangedAsync(context.OrganizationId, conversationId, ct).ConfigureAwait(false);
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

    /// <inheritdoc />
    public async Task<OpStatus> SetStateAsync(
        RequestContext context,
        Guid conversationId,
        ConversationState state,
        CancellationToken ct = default)
    {
        OpStatus gate = await _guard.GateAsync(context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        if (conversationId == Guid.Empty || !Enum.IsDefined(state))
        {
            return OpStatus.Invalid;
        }

        ConversationRecord? conversation = await _conversations
            .GetConversationAsync(context.OrganizationId, conversationId, ct)
            .ConfigureAwait(false);
        if (conversation is null || !await _guard.CanSeeAsync(context, conversation, ct).ConfigureAwait(false))
        {
            return OpStatus.NotFound;
        }

        bool mayAssign = CallerAccessGuard.HasAssign(context);
        bool assigneeWithHandle = CallerAccessGuard.IsAssignee(conversation, context)
            && context.Permissions.HasPermission(Permissions.OmnichannelConversationHandle);
        if (!mayAssign && !assigneeWithHandle)
        {
            return OpStatus.Forbidden;
        }

        bool updated = await _conversations
            .SetConversationStateAsync(context.OrganizationId, conversationId, state, ct)
            .ConfigureAwait(false);
        if (!updated)
        {
            return OpStatus.NotFound;
        }

        await _publisher.PublishConversationChangedAsync(context.OrganizationId, conversationId, ct).ConfigureAwait(false);
        return OpStatus.Ok;
    }
}
