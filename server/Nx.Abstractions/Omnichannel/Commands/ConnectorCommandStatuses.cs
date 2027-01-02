// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Abstractions.Omnichannel.Commands;

/// <summary>
/// The status words of a connector command's result. They are stored, so a value never changes; the connector writes them
/// and the host compares them.
/// </summary>
public static class ConnectorCommandStatuses
{
    /// <summary>A sign-in is being set up.</summary>
    public const string Starting = "starting";

    /// <summary>A sign-in waits for its QR code to be scanned.</summary>
    public const string Pending = "pending";

    /// <summary>The QR code was scanned and waits for a confirmation.</summary>
    public const string Scanned = "scanned";

    /// <summary>A sign-in ended with a connected account.</summary>
    public const string Connected = "connected";

    /// <summary>A sign-in was declined on the phone, or a received friend request was declined.</summary>
    public const string Declined = "declined";

    /// <summary>The provider no longer knows the sign-in.</summary>
    public const string LoginNotFound = "notfound";

    /// <summary>A re-sign-in scanned another account.</summary>
    public const string AccountMismatch = "account_mismatch";

    /// <summary>The command or its QR code ran out of time.</summary>
    public const string Expired = "expired";

    /// <summary>A sign-in was cancelled.</summary>
    public const string Cancelled = "cancelled";

    /// <summary>The command did not do what it was for.</summary>
    public const string Failed = "failed";

    /// <summary>The thread was marked seen.</summary>
    public const string Seen = "seen";

    /// <summary>The message was recalled.</summary>
    public const string Recalled = "recalled";

    /// <summary>The account was disconnected.</summary>
    public const string Disconnected = "disconnected";

    /// <summary>The account is connecting again.</summary>
    public const string Reconnecting = "reconnecting";

    /// <summary>The proxy was checked.</summary>
    public const string Checked = "checked";

    /// <summary>A poll act or a poll read was done.</summary>
    public const string Ok = "ok";

    /// <summary>A page of older history was stored.</summary>
    public const string Loaded = "loaded";

    /// <summary>There is no older history.</summary>
    public const string Exhausted = "exhausted";

    /// <summary>The read was held back to protect the account.</summary>
    public const string Throttled = "throttled";

    /// <summary>The feature is turned off.</summary>
    public const string Disabled = "disabled";

    /// <summary>A lookup found somebody.</summary>
    public const string Found = "found";

    /// <summary>A lookup found nobody.</summary>
    public const string NotFound = "not_found";

    /// <summary>The friend request was sent.</summary>
    public const string Sent = "sent";

    /// <summary>The provider throttled a friend endpoint.</summary>
    public const string Blocked = "blocked";

    /// <summary>A received friend request was accepted.</summary>
    public const string Accepted = "accepted";

    /// <summary>A sent friend request was withdrawn.</summary>
    public const string Withdrawn = "withdrawn";

    /// <summary>A platform operation completed.</summary>
    public const string Completed = "completed";
}
