// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Application.Chat;
using Nx.Contracts.Common;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Application.Omnichannel.Tags;

/// <summary>Permission gate and conversation visibility shared by the tag and quick-reply services.</summary>
internal static class ConversationAccess
{
    /// <summary>Requires an active caller holding <paramref name="permission"/>.</summary>
    public static async Task<OpStatus> GateAsync(
        IMemberDirectoryReader members,
        RequestContext context,
        string permission,
        CancellationToken ct)
    {
        MemberRecord? caller = await OrganizationMemberValidator
            .GetActiveCallerAsync(members, context, ct)
            .ConfigureAwait(false);
        if (caller is null)
        {
            return OpStatus.Unauthorized;
        }

        return context.Permissions.HasPermission(permission) ? OpStatus.Ok : OpStatus.Forbidden;
    }

    /// <summary>Evaluates the inbox visibility mode for the caller; assigners always see every conversation.</summary>
    public static async Task<bool> CanSeeAsync(
        IRoutingSettingsStore routing,
        RequestContext context,
        ConversationRecord conversation,
        CancellationToken ct)
    {
        if (context.Permissions.HasPermission(Permissions.OmnichannelConversationAssign))
        {
            return true;
        }

        RoutingSettings settings = await routing
            .GetSettingsAsync(context.OrganizationId, conversation.ChannelAccountId, ct)
            .ConfigureAwait(false);
        return VisibilityPolicy.CanSee(settings.Visibility, false, conversation.AssigneeMemberIds, context.MemberId.Value);
    }
}
