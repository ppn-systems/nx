// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.UI.Core.Localization;

namespace Nx.UI.ViewModels.Workspace.Timeline.FriendInvites;

/// <summary>The strings of the card of a received friend request, resolved once per language.</summary>
public sealed record FriendInviteLabels(
    string Line,
    string LineFormat,
    string Title,
    string Accept,
    string Decline,
    string Close,
    string AcceptNameFormat,
    string DeclineNameFormat,
    string Waiting,
    string Accepting,
    string Declining,
    string Accepted,
    string Declined,
    string NoLongerOpen,
    string UnknownFormat,
    string RefusedFormat,
    string NoRight,
    string AnsweringOff,
    string AccountNotReadyFormat,
    string AccountPausedFormat,
    string AnswerTooSoon,
    string AnswerWaiting,
    string AttemptsUsed,
    string DailyCap,
    string Changed,
    string Gone,
    string TooFast,
    string Failed)
{
    internal static FriendInviteLabels Create(LocalizationService loc)
        => new(
            loc.Get("FriendInviteLine"),
            loc.Get("FriendInviteLineFormat"),
            loc.Get("FriendInviteTitle"),
            loc.Get("FriendInviteAccept"),
            loc.Get("FriendInviteDecline"),
            loc.Get("FriendInviteClose"),
            loc.Get("FriendInviteAcceptNameFormat"),
            loc.Get("FriendInviteDeclineNameFormat"),
            loc.Get("FriendInviteWaiting"),
            loc.Get("FriendInviteAccepting"),
            loc.Get("FriendInviteDeclining"),
            loc.Get("FriendInviteAccepted"),
            loc.Get("FriendInviteDeclined"),
            loc.Get("FriendInviteNoLongerOpen"),
            loc.Get("FriendInviteOutcomeUnknownFormat"),
            loc.Get("FriendInviteRefusedFormat"),
            loc.Get("FriendInviteNoRight"),
            loc.Get("FriendInviteAnsweringOff"),
            loc.Get("FriendInviteAccountNotReadyFormat"),
            loc.Get("FriendInviteAccountPausedFormat"),
            loc.Get("FriendInviteAnswerTooSoon"),
            loc.Get("FriendInviteAnswerWaiting"),
            loc.Get("FriendInviteAttemptsUsed"),
            loc.Get("FriendInviteDailyCap"),
            loc.Get("FriendInviteChanged"),
            loc.Get("FriendInviteGone"),
            loc.Get("FriendInviteTooFast"),
            loc.Get("FriendInviteFailed"));
}
