// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Domain.Omnichannel.Friends;

namespace Nx.Abstractions.Omnichannel.Commands;

/// <summary>
/// The reason and error code words of a connector command's result. They are stored, so a value never changes. Never
/// provider text, ids or names.
/// </summary>
public static class ConnectorCommandReasons
{
    /// <summary><c>account_busy</c>.</summary>
    public const string AccountBusy = "account_busy";

    /// <summary><c>account_not_active</c>.</summary>
    public const string AccountNotActive = "account_not_active";

    /// <summary><c>account_not_found</c>.</summary>
    public const string AccountNotFound = "account_not_found";

    /// <summary><c>account_paused</c>.</summary>
    public const string AccountPaused = "account_paused";

    /// <summary><c>account_required</c>.</summary>
    public const string AccountRequired = "account_required";

    /// <summary><c>account_spacing</c>.</summary>
    public const string AccountSpacing = "account_spacing";

    /// <summary><c>already_friends</c>.</summary>
    public const string AlreadyFriends = "already_friends";

    /// <summary><c>already_requested</c>.</summary>
    public const string AlreadyRequested = "already_requested";

    /// <summary><c>blocked</c>.</summary>
    public const string Blocked = "blocked";

    /// <summary><c>changed</c>.</summary>
    public const string Changed = "changed";

    /// <summary><c>ended</c>.</summary>
    public const string Ended = "ended";

    /// <summary><c>expired</c>.</summary>
    public const string Expired = ChannelFriendRequestPolicy.ExpiredErrorCode;

    /// <summary><c>group_not_supported</c>.</summary>
    public const string GroupNotSupported = "group_not_supported";

    /// <summary><c>internal_error</c>.</summary>
    public const string InternalError = "internal_error";

    /// <summary><c>invalid_request</c>.</summary>
    public const string InvalidRequest = "invalid_request";

    /// <summary><c>operation_failed</c>.</summary>
    public const string OperationFailed = "operation_failed";

    /// <summary><c>listener_unavailable</c>.</summary>
    public const string ListenerUnavailable = "listener_unavailable";

    /// <summary><c>login_failed</c>.</summary>
    public const string LoginFailed = "login_failed";

    /// <summary><c>material_missing</c>.</summary>
    public const string MaterialMissing = "material_missing";

    /// <summary><c>no_login_in_progress</c>.</summary>
    public const string NoLoginInProgress = "no_login_in_progress";

    /// <summary><c>not_degraded</c>.</summary>
    public const string NotDegraded = "not_degraded";

    /// <summary><c>not_found</c>.</summary>
    public const string NotFound = "not_found";

    /// <summary><c>not_started</c>.</summary>
    public const string NotStarted = "not_started";

    /// <summary><c>not_supported</c>.</summary>
    public const string NotSupported = "not_supported";

    /// <summary><c>provider_error</c>.</summary>
    public const string ProviderError = "provider_error";

    /// <summary><c>provider_refused</c>.</summary>
    public const string ProviderRefused = "provider_refused";

    /// <summary><c>provider_throttled</c>.</summary>
    public const string ProviderThrottled = "provider_throttled";

    /// <summary><c>provider_unreachable</c>.</summary>
    public const string ProviderUnreachable = "provider_unreachable";

    /// <summary><c>proxy_not_found</c>.</summary>
    public const string ProxyNotFound = "proxy_not_found";

    /// <summary><c>proxy_unavailable</c>.</summary>
    public const string ProxyUnavailable = "proxy_unavailable";

    /// <summary><c>refused</c>.</summary>
    public const string Refused = "refused";

    /// <summary><c>rejected</c>.</summary>
    public const string Rejected = "rejected";

    /// <summary><c>stopped</c>.</summary>
    public const string Stopped = "stopped";

    /// <summary><c>superseded</c>.</summary>
    public const string Superseded = "superseded";

    /// <summary><c>uid_in_use</c>.</summary>
    public const string UidInUse = "uid_in_use";

    /// <summary><c>uid_mismatch</c>.</summary>
    public const string UidMismatch = "uid_mismatch";

    /// <summary><c>unknown</c>.</summary>
    public const string Unknown = "unknown";

    /// <summary><c>unsupported_command</c>.</summary>
    public const string UnsupportedCommand = "unsupported_command";

    /// <summary><c>unusable_answer</c>.</summary>
    public const string UnusableAnswer = "unusable_answer";
}
