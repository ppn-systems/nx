// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;

namespace Nx.UI.Core.Channels;

/// <summary>
/// Maps friend request outcomes to localization resource keys. Server codes are never echoed: every unknown input
/// becomes <see cref="Generic"/>. An empty key means "not an error".
/// </summary>
public static class FriendRequestOutcomeText
{
    /// <summary>Key used for every unknown outcome.</summary>
    public const string Generic = nameof(LocalizationService.FriendRequestFailedGeneric);

    /// <summary>Returns the resource key for a start packet answer; empty when it succeeded.</summary>
    public static string KeyForStart(OpStatus status, ChannelFriendRequestRefusal refusal)
        => refusal switch
        {
            ChannelFriendRequestRefusal.KillSwitchOff => nameof(LocalizationService.FriendRequestUnavailable),
            ChannelFriendRequestRefusal.CapabilityUnsupported => nameof(LocalizationService.FriendRequestUnsupported),
            ChannelFriendRequestRefusal.AccountNotActive => nameof(LocalizationService.FriendRequestAccountInactive),
            ChannelFriendRequestRefusal.AccountPaused => nameof(LocalizationService.FriendRequestAccountPaused),
            ChannelFriendRequestRefusal.DailyCapReached => nameof(LocalizationService.FriendRequestDailyCap),
            ChannelFriendRequestRefusal.CooldownActive => nameof(LocalizationService.FriendRequestCooldown),
            ChannelFriendRequestRefusal.LookupMissing => nameof(LocalizationService.FriendRequestLookupExpired),
            ChannelFriendRequestRefusal.InvalidPhone => nameof(LocalizationService.FriendRequestInvalidPhone),
            ChannelFriendRequestRefusal.InvalidGreeting => nameof(LocalizationService.FriendRequestInvalidGreeting),
            ChannelFriendRequestRefusal.UndoTargetMissing => nameof(LocalizationService.FriendRequestUndoTargetMissing),
            ChannelFriendRequestRefusal.FriendRequestOpen => nameof(LocalizationService.FriendRequestAlreadyReceived),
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
            ChannelFriendRequestStatus.NotFound => nameof(LocalizationService.FriendRequestNotFound),
            ChannelFriendRequestStatus.Blocked => nameof(LocalizationService.FriendRequestBlocked),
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
        return key is Generic or nameof(LocalizationService.FriendRequestExpired) ? KeyForUnknownChange(withdrawal) : key;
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
        => withdrawal ? nameof(LocalizationService.FriendRequestWithdrawUnknown) : nameof(LocalizationService.FriendRequestSendUnknown);

    private static string KeyForStatusOnly(OpStatus status)
        => status switch
        {
            OpStatus.Ok => string.Empty,
            OpStatus.Forbidden => nameof(LocalizationService.FriendRequestForbidden),
            OpStatus.Unavailable => nameof(LocalizationService.FriendRequestUnavailable),
            OpStatus.RateLimited => nameof(LocalizationService.FriendRequestTooFast),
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
            "expired" => nameof(LocalizationService.FriendRequestExpired),
            "already_friends" => nameof(LocalizationService.FriendRequestAlreadyFriends),
            "already_requested" => nameof(LocalizationService.FriendRequestAlreadyRequested),
            "rejected" => nameof(LocalizationService.FriendRequestRejected),
            "not_found" => nameof(LocalizationService.FriendRequestNotFound),
            "account_paused" => nameof(LocalizationService.FriendRequestAccountPaused),
            "account_not_active" => nameof(LocalizationService.FriendRequestAccountInactive),
            _ => Generic,
        };
}
