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
            loc.FriendInviteLine,
            loc.FriendInviteLineFormat,
            loc.FriendInviteTitle,
            loc.FriendInviteAccept,
            loc.FriendInviteDecline,
            loc.FriendInviteClose,
            loc.FriendInviteAcceptNameFormat,
            loc.FriendInviteDeclineNameFormat,
            loc.FriendInviteWaiting,
            loc.FriendInviteAccepting,
            loc.FriendInviteDeclining,
            loc.FriendInviteAccepted,
            loc.FriendInviteDeclined,
            loc.FriendInviteNoLongerOpen,
            loc.FriendInviteOutcomeUnknownFormat,
            loc.FriendInviteRefusedFormat,
            loc.FriendInviteNoRight,
            loc.FriendInviteAnsweringOff,
            loc.FriendInviteAccountNotReadyFormat,
            loc.FriendInviteAccountPausedFormat,
            loc.FriendInviteAnswerTooSoon,
            loc.FriendInviteAnswerWaiting,
            loc.FriendInviteAttemptsUsed,
            loc.FriendInviteDailyCap,
            loc.FriendInviteChanged,
            loc.FriendInviteGone,
            loc.FriendInviteTooFast,
            loc.FriendInviteFailed);
}
