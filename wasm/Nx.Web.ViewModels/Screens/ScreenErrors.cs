// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Sessions;
using Nx.Socket.Connection;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// Maps server outcomes to localization resource keys. Screens never show server text.
/// </summary>
public static class ScreenErrors
{
    /// <summary>Resource key shown when the request could not be sent or answered.</summary>
    public const string Network = "Error_Network";

    /// <summary>Resource key of a password shorter than the organization asks for; <c>{0}</c> is the needed length.</summary>
    public const string PasswordTooShort = "Error_PasswordTooShort";

    /// <summary>Maps a failed <see cref="OpStatus"/> to a resource key.</summary>
    public static string ForStatus(OpStatus status)
        => status switch
        {
            OpStatus.Ok => "Error_Generic",
            OpStatus.Unauthorized => "Error_Unauthorized",
            OpStatus.Forbidden => "Error_Forbidden",
            OpStatus.NotFound => "Error_NotFound",
            OpStatus.Invalid => "Error_Invalid",
            OpStatus.Conflict => "Error_Conflict",
            OpStatus.RateLimited => "Error_RateLimited",
            OpStatus.Unavailable => "Error_Unavailable",
            OpStatus.Fault => "Error_Generic",
            OpStatus.Stale => "Error_Stale",
            _ => "Error_Generic",
        };

    /// <summary>
    /// The one place that picks the text of a caught exception: a rejection means the server answered and said no, so
    /// it gets the text of its status; anything else is <see cref="Network"/>. The exception message is never used.
    /// Filter with <see cref="IsTransport"/> first, so the caller's own cancellation shows nothing.
    /// </summary>
    public static string ForException(Exception ex)
        => RequestRejectionMapper.TryMap(ex, out OpStatus status) ? ForStatus(status) : Network;

    /// <summary>
    /// Returns whether <paramref name="ex"/> is the server refusing a request for lack of permission. Only that refusal
    /// of an optional list (a fallback, names, pickers) is silent; every other one reaches the screen's error.
    /// </summary>
    public static bool IsForbidden(Exception ex) => RequestRejectionMapper.ToStatus(ex) == OpStatus.Forbidden;

    /// <summary>Maps a sign-in failure to a distinct resource key.</summary>
    public static string ForAuthFailure(IdentityAuthFailure failure)
        => failure switch
        {
            IdentityAuthFailure.None => "Login_Error_Generic",
            IdentityAuthFailure.InvalidRequest => "Login_Error_InvalidRequest",
            IdentityAuthFailure.NotProvisioned => "Login_Error_NotProvisioned",
            IdentityAuthFailure.InvalidCredentials => "Login_Error_InvalidCredentials",
            IdentityAuthFailure.AccountDisabled => "Login_Error_AccountDisabled",
            IdentityAuthFailure.OrganizationSuspended => "Login_Error_OrganizationSuspended",
            IdentityAuthFailure.SessionExpired => "Login_Error_SessionExpired",
            IdentityAuthFailure.SessionRevoked => "Login_Error_SessionRevoked",
            IdentityAuthFailure.RateLimited => "Login_Error_RateLimited",
            IdentityAuthFailure.PasswordChangeRequired => "Login_Error_PasswordChangeRequired",
            IdentityAuthFailure.InsufficientRolePriority => "Login_Error_InsufficientRolePriority",
            _ => "Login_Error_Generic",
        };

    /// <summary>
    /// Returns whether <paramref name="ex"/> is a failed request (refused or not exchanged): anything but the caller's own
    /// cancellation. The socket client also throws <see cref="OperationCanceledException"/> when the connection drops
    /// while a reply is awaited, so it propagates only when <paramref name="ct"/> is cancelled.
    /// </summary>
    public static bool IsTransport(Exception ex, CancellationToken ct)
        => ex is not OutOfMemoryException && !(ex is OperationCanceledException && ct.IsCancellationRequested);
}
