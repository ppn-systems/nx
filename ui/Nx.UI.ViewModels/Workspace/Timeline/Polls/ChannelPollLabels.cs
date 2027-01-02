// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Globalization;
using Nx.UI.Core.Localization;

namespace Nx.UI.ViewModels.Workspace.Timeline.Polls;

/// <summary>The strings of the card of a platform poll, resolved once per language.</summary>
public sealed record ChannelPollLabels(
    CultureInfo Culture,
    string TitleFormat,
    string NotRead,
    string Refresh,
    string UpdatedAtFormat,
    string Outdated,
    string CountFormat,
    string OwnChoice,
    string HiddenFormat,
    string Cut,
    string Ended,
    string FailedFormat,
    string TooSoon,
    string ShowMore,
    string Send,
    string TakeBack,
    string VoteAsFormat,
    string PendingFormat,
    string VotedByFormat,
    string CreatedByFormat,
    string Changed,
    string Busy,
    string Limit,
    string RefusedFormat,
    string UnknownFormat,
    string NotSentFormat,
    string End,
    string TooManyOptions,
    string Marked,
    string AddOption = "",
    string AddOptionPlaceholder = "",
    string Share = "")
{
    internal static ChannelPollLabels Create(LocalizationService loc)
        => new(
            loc.ActiveCulture,
            loc.ChannelPollTitle,
            loc.ChannelPollNotRead,
            loc.ChannelPollRefresh,
            loc.ChannelPollUpdatedAt,
            loc.ChannelPollOutdated,
            loc.ChannelPollCount,
            loc.ChannelPollOwnChoice,
            loc.ChannelPollHidden,
            loc.ChannelPollCut,
            loc.ChannelPollEnded,
            loc.ChannelPollFailed,
            loc.ChannelPollTooSoon,
            loc.ChannelPollShowMore,
            loc.ChannelPollSend,
            loc.ChannelPollTakeBack,
            loc.ChannelPollVoteAs,
            loc.ChannelPollPending,
            loc.ChannelPollVotedBy,
            loc.ChannelPollCreatedBy,
            loc.ChannelPollChangedNotice,
            loc.ChannelPollBusy,
            loc.ChannelPollLimit,
            loc.ChannelPollRefused,
            loc.ChannelPollUnknown,
            loc.ChannelPollNotSent,
            loc.ChannelPollEnd,
            loc.ChannelPollTooManyOptions,
            loc.ChannelPollMarked,
            loc.ChannelPollAddOptionLink,
            loc.ChannelPollAddOptionPlaceholder,
            loc.ChannelPollShareLink);
}
