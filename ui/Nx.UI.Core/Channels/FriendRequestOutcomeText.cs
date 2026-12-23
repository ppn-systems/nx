// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.FriendRequests;

namespace Nx.UI.Core.Channels;

/// <summary>
/// Maps friend request outcomes to localization resource keys. Server codes are never echoed: every unknown input
/// becomes <see cref="Generic"/>. An empty key means "not an error".
/// </summary>
public static class FriendRequestOutcomeText
{
    /// <summary>Key used for every unknown outcome.</summary>
    public const string Generic = "FriendRequestFailedGeneric";

    /// <summary>Returns the resource key for a start packet answer; empty when it succeeded.</summary>
    public static string KeyForStart(OpStatus status, ChannelFriendRequestRefusal refusal)
        => refusal switch
        {
            ChannelFriendRequestRefusal.KillSwitchOff => "FriendRequestUnavailable",
            ChannelFriendRequestRefusal.CapabilityUnsupported => "FriendRequestUnsupported",
            ChannelFriendRequestRefusal.AccountNotActive => "FriendRequestAccountInactive",
            ChannelFriendRequestRefusal.AccountPaused => "FriendRequestAccountPaused",
            ChannelFriendRequestRefusal.DailyCapReached => "FriendRequestDailyCap",
            ChannelFriendRequestRefusal.CooldownActive => "FriendRequestCooldown",
            ChannelFriendRequestRefusal.LookupMissing => "FriendRequestLookupExpired",
            ChannelFriendRequestRefusal.InvalidPhone => "FriendRequestInvalidPhone",
            ChannelFriendRequestRefusal.InvalidGreeting => "FriendRequestInvalidGreeting",
            ChannelFriendRequestRefusal.UndoTargetMissing => "FriendRequestUndoTargetMissing",
            ChannelFriendRequestRefusal.None => KeyForStatusOnly(status),
            _ => KeyForStatusOnly(status),
        };

    /// <summary>Returns the resource key for a poll result; empty when the status is not an error.</summary>
    public static string KeyForPoll(ChannelFriendRequestStatus status, string? errorCode)
        => status switch
        {
            ChannelFriendRequestStatus.NotFound => "FriendRequestNotFound",
            ChannelFriendRequestStatus.Blocked => "FriendRequestBlocked",
            ChannelFriendRequestStatus.Failed => KeyForFailureCode(errorCode),
            ChannelFriendRequestStatus.Found => string.Empty,
            ChannelFriendRequestStatus.Sent => string.Empty,
            ChannelFriendRequestStatus.Withdrawn => string.Empty,
            ChannelFriendRequestStatus.Pending => string.Empty,
            _ => Generic,
        };

    private static string KeyForStatusOnly(OpStatus status)
        => status switch
        {
            OpStatus.Ok => string.Empty,
            OpStatus.Forbidden => "FriendRequestForbidden",
            OpStatus.Unavailable => "FriendRequestUnavailable",
            OpStatus.RateLimited => "FriendRequestTooFast",
            OpStatus.Unauthorized => Generic,
            OpStatus.NotFound => Generic,
            OpStatus.Invalid => Generic,
            OpStatus.Conflict => Generic,
            OpStatus.Fault => Generic,
            OpStatus.Stale => Generic,
            _ => Generic,
        };

    private static string KeyForFailureCode(string? errorCode)
        => errorCode switch
        {
            "expired" => "FriendRequestExpired",
            "already_friends" => "FriendRequestAlreadyFriends",
            "already_requested" => "FriendRequestAlreadyRequested",
            "rejected" => "FriendRequestRejected",
            "not_found" => "FriendRequestNotFound",
            "account_paused" => "FriendRequestAccountPaused",
            "account_not_active" => "FriendRequestAccountInactive",
            _ => Generic,
        };
}
