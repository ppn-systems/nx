// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Net.Http;
using Nx.Domain.Omnichannel.Friends;
using Nx.Satellites.Runtime.Outbound;
using Zalo.Net.Contracts.Exceptions;

namespace Nx.Connector.Zalo.Commands;

/// <summary>What a friend endpoint failure means for Nx.</summary>
internal enum ZaloFriendOutcome
{
    /// <summary>The call succeeded.</summary>
    Ok,

    /// <summary>The user does not exist or is hidden from the lookup (not distinguished).</summary>
    NotFound,

    /// <summary>The two accounts are already friends.</summary>
    AlreadyFriends,

    /// <summary>A friend request is already pending.</summary>
    AlreadyRequested,

    /// <summary>The provider refused the call.</summary>
    Rejected,

    /// <summary>The provider throttled or blocked the account.</summary>
    Blocked,

    /// <summary>A network failure; nothing is retried.</summary>
    Transient,
}

/// <summary>
/// The only place that interprets a friend endpoint failure. Provider message text is matched here and never copied into a result,
/// a row or a log. Typed provider errors are thin: a non-success HTTP status arrives without a code, so a block is detected by text
/// until the package exposes a typed 429.
/// </summary>
internal static class ZaloFriendErrorMap
{
    /// <summary>Provider code of "no such account or hidden from phone search"; the package already reports it as an empty user.</summary>
    internal const int CodeNoSuchOrHidden = 216; // UNVERIFIED on a real account

    /// <summary>Provider code of a rate limit.</summary>
    internal const int CodeRateLimited = 227; // UNVERIFIED on a real account

    /// <summary>Provider code of "already friends".</summary>
    internal const int CodeAlreadyFriends = 1004; // UNVERIFIED on a real account

    /// <summary>Provider code of "request already sent".</summary>
    internal const int CodeAlreadyRequested = 1005; // UNVERIFIED on a real account

    /// <summary>Classifies a failure of a friend endpoint call.</summary>
    internal static ZaloFriendOutcome Classify(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        if (exception is ZaloApiException api)
        {
            if (api.Code == CodeRateLimited || api.Code == 429 || LooksLikeBlock(api.Message))
            {
                return ZaloFriendOutcome.Blocked;
            }

            return api.Code switch
            {
                CodeNoSuchOrHidden => ZaloFriendOutcome.NotFound,
                CodeAlreadyFriends => ZaloFriendOutcome.AlreadyFriends,
                CodeAlreadyRequested => ZaloFriendOutcome.AlreadyRequested,
                _ => ZaloFriendOutcome.Rejected,
            };
        }

        if (exception is HttpRequestException http && LooksLikeBlock(http.Message))
        {
            return ZaloFriendOutcome.Blocked;
        }

        return exception is HttpRequestException or TimeoutException or IOException or ProviderCallTimedOutException
            ? ZaloFriendOutcome.Transient
            : ZaloFriendOutcome.Rejected;
    }

    /// <summary>
    /// Classifies a failure of accepting or declining a received request. Only a provider code, or a throttle, says that
    /// Zalo refused; anything else leaves the outcome unknown. The code is <c>rejected</c> for a reason nobody knows.
    /// </summary>
    internal static (ChannelFriendAnswerOutcome Outcome, string Code) ClassifyAnswer(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        if (exception is ZaloApiException api && (api.Code is not null || api.HttpStatus == 429 || LooksLikeBlock(api.Message)))
        {
            ZaloFriendOutcome known = api.HttpStatus == 429 ? ZaloFriendOutcome.Blocked : Classify(api);
            return (known == ZaloFriendOutcome.Blocked ? ChannelFriendAnswerOutcome.Blocked : ChannelFriendAnswerOutcome.Refused, ErrorCode(known));
        }

        return exception is HttpRequestException http && LooksLikeBlock(http.Message)
            ? (ChannelFriendAnswerOutcome.Blocked, ErrorCode(ZaloFriendOutcome.Blocked))
            : (ChannelFriendAnswerOutcome.Unknown, "unknown");
    }

    /// <summary>Returns whether the provider text carries the anchored "HTTP 429" throttle marker (no other wording counts).</summary>
    internal static bool LooksLikeBlock(string? message)
        => !string.IsNullOrEmpty(message)
            && message.Contains("HTTP 429", StringComparison.Ordinal);

    /// <summary>The short snake_case code stored for an outcome.</summary>
    internal static string ErrorCode(ZaloFriendOutcome outcome) => outcome switch
    {
        ZaloFriendOutcome.NotFound => "not_found",
        ZaloFriendOutcome.AlreadyFriends => "already_friends",
        ZaloFriendOutcome.AlreadyRequested => "already_requested",
        ZaloFriendOutcome.Rejected => "rejected",
        ZaloFriendOutcome.Blocked => "blocked",
        ZaloFriendOutcome.Ok => "provider_error",
        ZaloFriendOutcome.Transient => "provider_error",
        _ => "provider_error",
    };
}
