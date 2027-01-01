// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Application.Access;
using Nx.Contracts.Common;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Application.Omnichannel;

/// <summary>
/// Caller gate and conversation visibility checks shared by the omnichannel application services. Permissions are
/// re-checked here for every operation (defense in depth); the organization always comes from the <see cref="RequestContext"/>.
/// </summary>
public sealed class CallerAccessGuard
{
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly IConversationStore _conversations;

    /// <summary>Initializes a new <see cref="CallerAccessGuard"/>.</summary>
    public CallerAccessGuard(IMemberDirectoryReader memberDirectory, IConversationStore conversations)
    {
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(conversations);

        _memberDirectory = memberDirectory;
        _conversations = conversations;
    }

    /// <summary>Whether the caller must be restricted by the routing visibility policy: every caller without the assign permission.</summary>
    [SuppressMessage(
        "Performance",
        "CA1822:Mark members as static",
        Justification = "Instance member kept so the visibility decision stays on the guard that owns the routing policy; the call site is outside this change.")]
    public bool AppliesVisibility(RequestContext context) => !HasAssign(context);

    /// <summary>Whether the caller holds the assign permission.</summary>
    public static bool HasAssign(RequestContext context)
        => context.Permissions.HasPermission(Permissions.OmnichannelConversationAssign);

    /// <summary>Whether the caller is one of the conversation assignees.</summary>
    public static bool IsAssignee(ConversationRecord conversation, RequestContext context)
    {
        ArgumentNullException.ThrowIfNull(conversation);

        for (int i = 0; i < conversation.AssigneeMemberIds.Count; i++)
        {
            if (conversation.AssigneeMemberIds[i] == context.MemberId.Value)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Checks that the caller is an active member holding <paramref name="permission"/>.</summary>
    public Task<OpStatus> RequirePermissionAsync(RequestContext context, string permission, CancellationToken ct)
        => CallerAccess.RequireActivePermissionAsync(_memberDirectory, context, permission, ct);

    /// <summary>
    /// The conversation when it exists and the caller may see it under the routing visibility policy, otherwise
    /// <see langword="null"/>: a hidden conversation looks like a missing one.
    /// </summary>
    public async Task<RoutedConversation?> FindVisibleAsync(RequestContext context, Guid conversationId, CancellationToken ct)
    {
        RoutedConversation? routed = await _conversations
            .GetRoutedConversationAsync(context.OrganizationId, conversationId, ct)
            .ConfigureAwait(false);
        return routed is not null && CanSee(context, routed) ? routed : null;
    }

    /// <summary>Whether the caller may see the conversation with the given id; a missing conversation is reported by the store call itself.</summary>
    public async Task<bool> CanSeeConversationAsync(RequestContext context, Guid conversationId, CancellationToken ct)
    {
        if (HasAssign(context))
        {
            return true;
        }

        RoutedConversation? routed = await _conversations
            .GetRoutedConversationAsync(context.OrganizationId, conversationId, ct)
            .ConfigureAwait(false);
        // A missing conversation is reported by the store call itself.
        return routed is null || CanSee(context, routed);
    }

    private static bool CanSee(RequestContext context, RoutedConversation routed)
        => VisibilityPolicy.CanSee(routed.Visibility, HasAssign(context), routed.Conversation.AssigneeMemberIds, context.MemberId.Value);
}
