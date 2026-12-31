// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.UI.Core.Omnichannel;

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
            ChannelFriendRequestRefusal.FriendRequestOpen => "FriendRequestAlreadyReceived",
            ChannelFriendRequestRefusal.AnswerTooSoon => KeyForStatusOnly(status),
            ChannelFriendRequestRefusal.AnswerWaiting => KeyForStatusOnly(status),
            ChannelFriendRequestRefusal.AnswerAttemptsUsed => KeyForStatusOnly(status),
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

    /// <summary>
    /// Returns the resource key for the end of a request that changes something at the provider (a send or a
    /// withdrawal). Where no known cause says it did not arrive, the text says that nobody knows.
    /// </summary>
    /// <param name="poll">The last answer, or null when the wait ended without one.</param>
    /// <param name="withdrawal">True for a withdrawal, false for a send.</param>
    public static string KeyForChangePoll(ChannelFriendRequestPoll? poll, bool withdrawal)
    {
        if (poll is null)
        {
            return KeyForUnknownChange(withdrawal);
        }

        string key = poll.Status == OpStatus.Ok
            ? KeyForPoll(poll.RequestStatus, poll.ErrorCode)
            : KeyForStart(poll.Status, ChannelFriendRequestRefusal.None);
        return key is Generic or "FriendRequestExpired" ? KeyForUnknownChange(withdrawal) : key;
    }

    /// <summary>
    /// Returns the resource key for the refused start of a send or a withdrawal. A start that faulted may have
    /// reached the server.
    /// </summary>
    public static string KeyForChangeStart(OpStatus status, ChannelFriendRequestRefusal refusal, bool withdrawal)
        => status == OpStatus.Fault && refusal == ChannelFriendRequestRefusal.None
            ? KeyForUnknownChange(withdrawal)
            : KeyForStart(status, refusal);

    private static string KeyForUnknownChange(bool withdrawal)
        => withdrawal ? "FriendRequestWithdrawUnknown" : "FriendRequestSendUnknown";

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
