// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Net.Http;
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

        return exception is HttpRequestException or TimeoutException or IOException
            ? ZaloFriendOutcome.Transient
            : ZaloFriendOutcome.Rejected;
    }

    /// <summary>Returns whether the provider text means the account was throttled or blocked.</summary>
    internal static bool LooksLikeBlock(string? message)
        => !string.IsNullOrEmpty(message)
            && (message.Contains("HTTP 429", StringComparison.Ordinal)
                || message.Contains("rate limit", StringComparison.OrdinalIgnoreCase)
                || message.Contains("too many request", StringComparison.OrdinalIgnoreCase)
                || message.Contains("blocked", StringComparison.OrdinalIgnoreCase));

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
