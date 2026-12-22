// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Logging;

namespace Nx.Application.Omnichannel.Friends;

/// <summary>Log definitions of the friend request service: ids, a kind and a refusal code only, never a phone, greeting or provider id.</summary>
internal static class ChannelFriendRequestLogging
{
    private static readonly Action<ILogger, Guid, Guid, Guid, byte, Exception?> s_started = LoggerMessage.Define<Guid, Guid, Guid, byte>(
        LogLevel.Information,
        new EventId(2220, nameof(FriendRequestStarted)),
        "Friend request started OrganizationId={OrganizationId}, MemberId={MemberId}, RequestId={RequestId}, Kind={Kind}.");

    private static readonly Action<ILogger, Guid, Guid, byte, Exception?> s_refused = LoggerMessage.Define<Guid, Guid, byte>(
        LogLevel.Information,
        new EventId(2221, nameof(FriendRequestRefused)),
        "Friend request refused OrganizationId={OrganizationId}, MemberId={MemberId}, Refusal={Refusal}.");

    public static void FriendRequestStarted(this ILogger logger, Guid organizationId, Guid memberId, Guid requestId, byte kind)
        => s_started(logger, organizationId, memberId, requestId, kind, null);

    public static void FriendRequestRefused(this ILogger logger, Guid organizationId, Guid memberId, byte refusal)
        => s_refused(logger, organizationId, memberId, refusal, null);
}
