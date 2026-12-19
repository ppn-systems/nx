// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Application.Chat;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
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
    private readonly IRoutingSettingsStore _routing;

    /// <summary>Initializes a new <see cref="CallerAccessGuard"/>.</summary>
    public CallerAccessGuard(IMemberDirectoryReader memberDirectory, IConversationStore conversations, IRoutingSettingsStore routing)
    {
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(routing);

        _memberDirectory = memberDirectory;
        _conversations = conversations;
        _routing = routing;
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
    public async Task<OpStatus> GateAsync(RequestContext context, string permission, CancellationToken ct)
    {
        MemberRecord? caller = await OrganizationMemberValidator
            .GetActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (caller is null)
        {
            return OpStatus.Unauthorized;
        }

        return context.Permissions.HasPermission(permission) ? OpStatus.Ok : OpStatus.Forbidden;
    }

    /// <summary>Whether the caller may see the conversation under the routing visibility policy.</summary>
    public async Task<bool> CanSeeAsync(RequestContext context, ConversationRecord conversation, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(conversation);

        if (HasAssign(context))
        {
            return true;
        }

        RoutingSettings settings = await _routing
            .GetSettingsAsync(context.OrganizationId, conversation.ChannelAccountId, ct)
            .ConfigureAwait(false);
        return VisibilityPolicy.CanSee(settings.Visibility, false, conversation.AssigneeMemberIds, context.MemberId.Value);
    }

    /// <summary>Whether the caller may see the conversation with the given id; a missing conversation is reported by the store call itself.</summary>
    public async Task<bool> CanSeeConversationAsync(RequestContext context, Guid conversationId, CancellationToken ct)
    {
        if (HasAssign(context))
        {
            return true;
        }

        ConversationRecord? conversation = await _conversations
            .GetConversationAsync(context.OrganizationId, conversationId, ct)
            .ConfigureAwait(false);
        // A missing conversation is reported by the store call itself.
        return conversation is null || await this.CanSeeAsync(context, conversation, ct).ConfigureAwait(false);
    }

    /// <summary>Whether the first replier of an unassigned conversation claims it under the routing settings.</summary>
    public async Task<bool> IsFirstReplierClaimEnabledAsync(RequestContext context, ConversationRecord conversation, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(conversation);

        RoutingSettings settings = await _routing
            .GetSettingsAsync(context.OrganizationId, conversation.ChannelAccountId, ct)
            .ConfigureAwait(false);
        return settings.Mode == RoutingMode.SelfClaim && settings.AutoAssignFirstReplier;
    }
}
